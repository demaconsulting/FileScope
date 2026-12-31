# ![FileScope: Safe, consistent file and path access for .NET][hero]

[![GitHub forks][badge-forks]][link-forks]
[![GitHub stars][badge-stars]][link-stars]
[![GitHub contributors][badge-contributors]][link-contributors]
[![License][badge-license]][link-license]
[![Build][badge-build]][link-build]
[![Quality Gate][badge-quality]][link-quality]
[![Security][badge-security]][link-security]
[![NuGet][badge-nuget]][link-nuget]

<!-- IMPORTANT: All links in this file must be absolute URLs.
     This file is distributed in packages and relative links will not resolve. -->

FileScope is a dependency-free .NET library that gives tools, agent hosts, and their tests one consistent, safe way to
work with the file system: paths resolved against an explicit base, a user-chosen policy for symbolic links and
junctions, and reads and writes that are decided on the files actually opened.

## What FileScope guarantees

You choose one of three security levels, and each level is fixed:

| Level | Setting | Links | Hard links |
| --- | --- | --- | --- |
| 1. Anything goes | `Scope.Trusted` / `Follow` | Followed | Allowed |
| 2. I have links but stay under my roots | `Contained` + `Within` | Under a root only | Refused by default |
| 3. Trust nothing (default) | `Contained` + `Block` | None | Refused by default |

At level 1 (`Scope.Trusted()`, `LinkMode.Follow`) there are no roots and the caller takes responsibility. Level 3 is the
default. At levels 2 and 3, hard links are refused unless the caller opts in with `AllowHardLinks`, which applies at
either contained level, to reads, writes, deletions, and moves alike.

A root is not necessarily reachable in full. At levels 2 and 3 a scope can also carry deny patterns
(`ScopeOptions.DenyPatterns`, for example `**/.git` or `docs/secrets/**`): paths below a root that it never reads,
lists, queries, writes, creates, deletes, or moves, however they are reached:

| Level | `DenyPatterns` |
| --- | --- |
| 1. Anything goes | Refused when the scope is created (`InvalidOption`): there is no boundary to enforce them on |
| 2. I have links but stay under my roots | Enforced on every operation, including both ends of a move |
| 3. Trust nothing (default) | Enforced on every operation, including both ends of a move |

A deny pattern can only refuse. A denied entry that exists, and the denied final name of a write, a creation, a
deletion, or a move, are refused with `Denied`, also when nothing is there, and the refusal confirms that the path is
denied. A read of a name that does not exist is the exception: it stays `NotFound`, as do the missing folders on the way
to it, because nothing was opened to decide on (a residual that the CHANGELOG and the threat model state). A listing
leaves a denied entry out and reports it as a diagnostic (`ScopedListing.Diagnostics`) rather than omitting it silently.

A write is made at a name, and a symbolic link or junction at that name means what the level says:

| Level | A write at a name that is a link |
| --- | --- |
| 1. Anything goes | The link is replaced as a name (unchanged) |
| 2. I have links but stay under my roots | The target is replaced if it is under a folder root; else refused |
| 3. Trust nothing (default) | Refused |

At level 2 the link is resolved without a race, the link stays, and a write never lands outside the roots. A hard-linked
name is never written in place: it is refused at levels 2 and 3 unless `AllowHardLinks`, and then only its name is
replaced.

The target of a write through a link at level 2 must be under a folder root of the same scope, and that scope must
not be read-only; a hard-linked target is refused unless `AllowHardLinks`, and then only its name is replaced, as for
a written name. `CreateNew` never follows anything: any existing entry at the name, a link (dangling or not) or a
hard-linked file included, is refused with `Exists` at every level.

Some operations act on a name and never follow it, and each level fixes what they do with a link or a hard-linked name
at it. `Delete` removes only that name (with `AllowHardLinks`, a hard-linked name goes and the other names keep the
file):

| Level | `Delete` of a link | `Delete` of a hard-linked name |
| --- | --- | --- |
| 1. Anything goes | Removed, not its target | Removed |
| 2. I have links but stay under my roots | Removed, not its target | Refused unless `AllowHardLinks` |
| 3. Trust nothing (default) | Refused (`Block` never touches one) | Refused unless `AllowHardLinks` |

`DeleteTree` follows the same rule for a link anywhere inside the tree, at any depth, and for a path that is itself a
link: at levels 1 and 2 the link is removed as a name and its target is never entered or touched, and at level 3 the
deletion is refused with `LinkRefused` before anything is removed, so the whole tree is left as it was.

`CreateFolder` at a name that is a link follows the level as a write does:

| Level | `CreateFolder` at a name that is a link |
| --- | --- |
| 1. Anything goes | A link to a folder is a folder that exists |
| 2. I have links but stay under my roots | A link to a folder under a root is a folder that exists; else refused |
| 3. Trust nothing (default) | Refused |

`CreateFolder` creates the folders missing on the way relative to verified folder handles, treats a folder that is
already there (a root included) as a success that creates nothing, and never creates anything through a link: a link to
a file or a dangling link is refused with `Exists`, and no folder is created from a link's text. A file root or a
read-only scope refuses it with `Denied`.

`Move` renames or moves a file, a folder, or a link. It is a name operation: it never follows a link at the source or at
the destination and never copies. A link at the source is moved as a name, its target untouched; a link at the
destination (to a file or to a folder, dangling or not) is replaced as a name, never followed, and only when the caller
asks for `overwrite`:

| Level | `Move` of a link, or onto a link | `Move` of a hard-linked name, or onto one |
| --- | --- | --- |
| 1. Anything goes | Moved or replaced as a name, never followed | Moved or replaced |
| 2. I have links but stay under my roots | Moved or replaced as a name | Refused unless `AllowHardLinks` |
| 3. Trust nothing (default) | Refused at either end (`Block` never touches one) | Refused unless `AllowHardLinks` |

At levels 2 and 3 a hard-linked source, or a hard-linked destination that would be replaced, moves or is replaced as
that name only (the other names keep their content); a moved link's target is not checked again at the move, a link
being decided when it is used. An existing destination is `Exists` unless `overwrite` is set and it is a file or a link
name; a folder never replaces anything and is never replaced. A root, or a folder that holds a root, is not moved
(decided by file identity), and the file of a file root is not moved; a read-only scope refuses every move. A move
between mounted file systems is refused with `MountCrossing` and never copies. A move refused by a decision creates no
folder. The move is one rename relative to the verified folders of both ends that never replaces a destination that was
not meant to be replaced; where the system cannot do that it fails and moves nothing. Both names are verified as the
rename is made (and a deletion verifies its name as it removes it), so a name that was swapped after the decision is
refused with `Changed` and nothing is moved or removed.

No operation of a scope deletes, replaces, or moves a root, the file of a file root, or a folder that holds a root
(decided by file identity, never by path text, and before anything is changed): `DeleteTree` of a folder that holds a
nested root is refused with `NotRegularFile` and deletes nothing first, and `Delete`, `DeleteIf`, a replacing write, or
a move of the file of a file root is `Denied`, also when a folder root holds the same file.

At level 1 a write never goes through a link **at the final name**, which is replaced as a name, but a link to a
folder **on the way** is followed like any path there, so a write to `linked-folder/out.pdf` lands wherever the link
leads. That is inherent to level 1, which has no roots; levels 2 and 3 are what stop it.

A root that lies inside another root of the scope is opened through that root under the same level, never by its own
path: a link planted inside a root cannot redirect a root nested in it. Which root lies inside which is decided by the
file system, not by how the roots are written (an alias, a link to the outer root, a short name, another case or form,
or the order given change nothing). A nested root that needs a link the level refuses is rejected when the scope is
created; name its real path instead. Where an absolute link target lands at level 2 is decided the same way: by the
folders its path stands in, never by how the target is written.

Checks are made on the file that was actually opened (by handle), so a link swapped in between a check and a use cannot
redirect an operation. Every feature maps onto these levels; no feature adds its own exception.

## Features

- 🧭 **Path Model**: Join, normalize, and resolve against an explicit base, never the working directory
- 🔗 **Link Policy**: Choose how symbolic links and junctions are treated: `follow`, `within`, or `block`
- 🔒 **Race-Safe Containment**: Contained scopes check the handle they opened, not the path text
- 💾 **Atomic Outputs**: Writes replace the destination in one step, never in place, follow your link level at a link
  name, and create
  missing folders
- 🌊 **Streaming Atomic Writes**: `OpenWriteAtomic` and `Write` stream large outputs; the old content stays until commit
- 📝 **Crash-Safe Log Stream**: `CreateOrReplace` replaces the destination when it is opened and returns a normal
  write stream, so entries written one by one survive a crash
- ✨ **Exclusive Creation**: `CreateNew` fails if any entry has the name (a link included, never followed), with no
  check-then-write gap, and creates missing folders
- 📁 **Folder Creation**: `CreateFolder` creates a folder and its missing parents relative to verified handles, is
  idempotent, never creates anything through a link, and has a `TryCreateFolder` form
- 🚚 **Move and Rename**: `Move` renames or moves a file, a folder, or a link as a name, never follows a link, never
  copies, replaces an existing file or link only with `overwrite`, and has a `TryMove` form
- 🪢 **Hard-Link Refusal**: Contained scopes won't read, report on, write, delete, or move a hard-linked file unless
  allowed
- 🎯 **Folder or File Roots**: a file root behaves like a folder root that contains only that file, found by its file
  identity (a different file with the same name, or a case variant, is refused); it is read-only
- 🏛️ **Roots Are Never Changed**: no operation of a scope deletes, replaces, or moves a root, the file of a file root,
  or a folder that holds a root, decided by file identity and never by path text, before anything is removed
- 🙈 **Deny Patterns**: `ScopeOptions.DenyPatterns` (for example `**/.git`) withholds parts of a root from every
  operation of a contained scope, matched on the real path of the opened entry and ignoring case; never allows
  anything, and is refused at the follow level
- 🚧 **Fails Closed**: Contained scopes refuse network and unknown file systems unless you accept less
- ⚠️ **Reduced-Guarantee Reports**: With that opt-in, no operation loses a guarantee without a report
- 🚦 **Decisions Without Exceptions**: `Try` forms of reads, writes, lists, and deletes return the fault
- 🔎 **Existence Checks**: `Exists` (any entry), `FileExists` (regular file), and `FolderExists`, each with a
  `Try` form (`TryExists`, `TryFileExists`, `TryFolderExists`) that returns the fault instead of throwing
- 🛠️ **Trusted Scope for Tools**: `Scope.Trusted()` follows links from the working directory read once; disposal is
  optional
- 🧹 **Scratch Workspaces and Tree Deletion**: `ScratchDirectory` (a unique temporary workspace for tools and tests)
  and `DeleteTree` never follow a link
- 🗂️ **Empty-Folder Deletion**: `DeleteEmptyFolder` removes a folder only if it is empty and not a link
- 🚫 **Delete Never Touches a Link at Level 3**: `Delete` removes a link as the link at levels 1 and 2 and refuses it at
  level 3; `DeleteTree` removes a link inside the tree as the link at levels 1 and 2 and at level 3 refuses a tree that
  contains one, before anything is removed
- 🔏 **Delete If Unchanged**: `DeleteIf` lets you inspect the opened file and deletes that same file only if you
  accept it
- 🧽 **Crash Cleanup**: temporary files are named by a stable pattern (`Scope.IsTemporaryName`), and
  `DeleteStaleTemporaries` removes old leftovers of killed writes without ever following a link
- 💾 **Durable or Relaxed Writes**: by default atomic writes flush their content, and on Linux and macOS also the
  folder, so they survive a power loss (Windows journals the rename but cannot flush the folder; see *Platform Notes*);
  `ScopeOptions.Durability = Durability.Relaxed` skips the flushes and keeps the atomic replace
- 🔗 **Named Link Refusals**: a `LinkRefused` refusal names the refused link as you wrote it (`LinkPath`) when the link
  is a component of the path you wrote, never its target
- 🧰 **Scratch Fixture Helpers**: `ScratchDirectory.Write`, `WriteText`, and `CreateFolder` create test fixtures
  and return the full path
- 🏷️ **Native Scratch Names**: `ScratchDirectory.NativePathOf` applies the platform's own naming rules where
  `PathOf` applies the portable rules
- 🔗 **Link Fixtures for Tests**: `ScratchDirectory.TryCreateLink` and `CanCreateLink` create hard links, junctions,
  and symbolic links inside the scratch folder with no process spawned and no privilege for hard links and junctions;
  a missing kind comes back as a reason, and `FILESCOPE_REQUIRE_LINKS=1` turns a skip into a failure in CI
- 🪪 **Real Path and File Identity**: `GetRealPath`, `FileId`, and `IsSameFile` see through links and hard links
- 🌐 **Glob Patterns**: `*`, `**`, `?`, `[...]`, opt-in `{a,b}`, and ordered `!` excludes, ignoring case by default
- 🌲 **Loop-Safe Traversal**: Links found while walking aren't entered unless asked; no folder is visited twice
- 📎 **Resource Resolver**: `IResourceResolver` reads the content a document references (an image, an include) from a
  `Scope`, from memory (`MemoryResources`), or from anything a host supplies; a remote, network, or device reference is
  refused before any I/O
- 🧱 **Resolver Decorators**: `Overlay` (unsaved memory over files, with `Hide`), `WithLimits`, `Recording`, `Filter`,
  `WithSearchFolders`, and `WithCancellation` compose and never weaken the resolver they wrap
- 🎛️ **Shared Command-Line Options**: `FileAccessCommandLine` parses `--file-access` and `--allow-root` for tools that
  open files named by documents or configuration files (tools that only open user-named or own-state files do not
  expose them), with the same values, defaults, help lines, and messages, validates them before any input is read,
  and creates the content scope of the run; it never accepts reduced guarantees or hard links
- 🧮 **Deterministic Results**: Matches are deduplicated and in ordinal order, with counts and diagnostics
- 🧪 **In-Memory Matching**: Match zip entries or report paths with the same engine and no disk access
- 🚫 **Banned-API List for Adopters**: An opt-in list that keeps `System.IO` file APIs from bypassing FileScope
- 📖 **API Reference Included**: Markdown API reference ships in the package's `api/` folder
- 🧩 **No Dependencies**: Adds no runtime package dependencies to your application
- 🖥️ **Cross-Platform**: Runs on Windows, Linux, and macOS, on .NET 8, 9, 10, and 11
- 🛡️ **Continuous Compliance**: CI generates evidence using [Continuous Compliance][link-continuous-compliance]

**Planned, not part of the current API**: in-place rewriting with change detection (`Scope.ReplaceInPlace`),
`ConfigLocator`, and `VariableExpander` (see the [User Guide][link-guide]). They are additive and arrive in later
releases. Until they exist, FileScope does not detect a file that changes between a tool's read and its write; the
threat model states this residual risk (R22) and what a host or tool must do meanwhile. Deny patterns are new in
`0.4.0`, which is not yet released; their residual risks (R21 and R34) are in the threat model.

## Installation

Requires .NET 8 or later.

```bash
dotnet add package DemaConsulting.FileScope
```

FileScope is stable, and its public API is frozen: `0.1.0` (2026-12-15) was the first stable release, and the current
release is `0.2.0` (2026-12-19), whose additions joined the shipped baseline, so the frozen API is the 0.2.0 API
(the 0.1.0 surface plus the 0.2.0 additions). The next release, `0.2.1`, is a patch release that adds the resource
resolver and lets a root be a single file (see the [Changelog](CHANGELOG.md)). Because FileScope is stable, a tool or
library that depends on it can ship stable versions too (NuGet refuses to pack a stable package that depends on a
prerelease package, `NU5104`). See [Release Status][link-guide-stability] for the stability criteria and the
[Changelog](CHANGELOG.md) for what each release contains.

To keep new code from bypassing FileScope, enable the opt-in banned-API list: set
`<FileScopeBannedApis>true</FileScopeBannedApis>` in your project and reference the
`Microsoft.CodeAnalysis.BannedApiAnalyzers` package. See [Banned APIs][link-guide-banned].

## Getting Started

```csharp
using DemaConsulting.FileScope;

// A command-line tool: a trusted scope follows links; its base is the working directory, read once
using var scope = Scope.Trusted();
var text = scope.ReadAllText("docs/input.md");
scope.WriteAllText("reports/summary.md", text);   // atomic replace; missing folders are created

// A large output: streamed into a temporary file, committed when the action returns
scope.Write("reports/large.bin", stream => stream.Write(new byte[] { 1, 2, 3 }));

// Temporary work in a unique owner-only folder, removed on dispose (DEMA_KEEP_TEMP=1 keeps it)
using var scratch = ScratchDirectory.Create("my-tool");
scope.WriteAllText(FsPath.Join(scratch.Path, "work.txt"), text);

// Same-file refusal, also through links and hard links
if (scope.FileExists("reports/summary.md") && scope.IsSameFile("docs/input.md", "reports/summary.md"))
{
    Console.WriteLine("The output must not be the input.");
}

// Globs: ordered '!' excludes, sorted results, and diagnostics instead of silently missing files
var docs = scope.Glob(PatternList.Of("docs/**/*.md", "!docs/generated/**"));
foreach (var match in docs.Matches)
{
    Console.WriteLine(match.RelativePath);
}

// An agent host: contain the workspace, following links only when they stay inside it
using var workspace = Scope.Contained(workspaceFolder, ["."], LinkMode.Within);
if (!workspace.TryReadAllText(requestedPath, out var content, out var decision))
{
    Console.WriteLine($"Refused ({decision.Fault}): {decision.Message}");   // e.g. OutsideRoots, LinkRefused
}

// A document that references an image: read it from the scope, or from memory over the scope (unsaved text wins)
var document = ContentLocation.Parse("docs/doc.md");
var resolver = new MemoryResources().Add("docs/doc.md", editorText).Overlay(workspace);
if (!resolver.TryOpen("img/logo.png", document, out var image, out var refusal))
{
    Console.WriteLine($"{refusal.Fault}: {refusal.Message}");   // NotFound, RemoteRefused for https:, OutsideRoots, ...
}
else
{
    using (image) { /* image.Stream, image.Location, image.Length */ }
}

// Paths: Join refuses a rooted later segment instead of silently dropping the base
var output = FsPath.Join(outputFolder, "reports", "summary.md");
```

## API Reference

The NuGet package includes a Markdown API reference, generated by [ApiMark][link-apimark] from the XML
documentation comments. It is in the `api/` folder at the root of the package: start at `api/api.md` (the
index), open a namespace page for an overview and a usage example, then follow the links to the type and
member pages you need. After a restore, the files are in the NuGet global-packages folder, for example
`~/.nuget/packages/demaconsulting.filescope/<version>/api/api.md` (run
`dotnet nuget locals global-packages --list` to find the folder), so an IDE or a coding agent can read them
without network access. For example, the `Scope` page lists every read, write, listing, and deletion with its
`Try` form, and the `PathFault` page explains each reason an operation can be refused.

## Learn More

The [User Guide][link-guide] covers everything else:

- [Concepts: scopes, roots, link modes, local file systems, and glob patterns][link-guide-concepts]
- [Usage examples for tools and agent hosts][link-guide-usage]
- [The command-line contract tools inherit][link-guide-cli]
- [Testing code that uses FileScope][link-guide-testing]
- [Banned APIs: keep a project from bypassing FileScope][link-guide-banned]
- [Platform notes: Windows, Linux, and macOS][link-guide-platform]
- [Advertised features with stable identifiers][link-guide-features]
- [Release status and the path to a stable version][link-guide-stability]
- [The security model: the three levels, the staircase heatmap, and how it is kept true][link-security-model]

## Documentation

Generated documentation includes:

- **Build Notes**: Release information and changes
- **User Guide**: Comprehensive usage documentation
- **Security Model**: The three levels, the staircase heatmap, and how the model is kept true
- **Code Quality Report**: CodeQL and SonarCloud analysis results
- **Requirements**: Functional and non-functional requirements
- **Requirements Justifications**: Detailed requirement rationale
- **Trace Matrix**: Requirements to test traceability

## Contributing

Contributions are welcome. See [CONTRIBUTING.md][link-contributing] for development setup, coding
standards, and the pull request process.

## License

Copyright (c) DEMA Consulting. Licensed under the MIT License. See [LICENSE][link-license] for details.

By contributing to this project, you agree that your contributions will be licensed under the MIT License.

<!-- Image References -->
[hero]: https://raw.githubusercontent.com/demaconsulting/FileScope/main/docs/images/hero.png

<!-- Badge References -->
[badge-forks]: https://img.shields.io/github/forks/demaconsulting/FileScope?style=plastic
[badge-stars]: https://img.shields.io/github/stars/demaconsulting/FileScope?style=plastic
[badge-contributors]: https://img.shields.io/github/contributors/demaconsulting/FileScope?style=plastic
[badge-license]: https://img.shields.io/github/license/demaconsulting/FileScope?style=plastic
[badge-build]: https://img.shields.io/github/actions/workflow/status/demaconsulting/FileScope/build_on_push.yaml?style=plastic
[badge-quality]: https://sonarcloud.io/api/project_badges/measure?project=demaconsulting_FileScope&metric=alert_status
[badge-security]: https://sonarcloud.io/api/project_badges/measure?project=demaconsulting_FileScope&metric=security_rating
[badge-nuget]: https://img.shields.io/nuget/v/DemaConsulting.FileScope?style=plastic

<!-- Link References -->
[link-forks]: https://github.com/demaconsulting/FileScope/network/members
[link-stars]: https://github.com/demaconsulting/FileScope/stargazers
[link-contributors]: https://github.com/demaconsulting/FileScope/graphs/contributors
[link-license]: https://github.com/demaconsulting/FileScope/blob/main/LICENSE
[link-build]: https://github.com/demaconsulting/FileScope/actions/workflows/build_on_push.yaml
[link-quality]: https://sonarcloud.io/dashboard?id=demaconsulting_FileScope
[link-security]: https://sonarcloud.io/dashboard?id=demaconsulting_FileScope
[link-nuget]: https://www.nuget.org/packages/DemaConsulting.FileScope
[link-continuous-compliance]: https://github.com/demaconsulting/ContinuousCompliance
[link-apimark]: https://github.com/demaconsulting/ApiMark
[link-contributing]: https://github.com/demaconsulting/FileScope/blob/main/CONTRIBUTING.md
[link-guide]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/introduction.md
[link-guide-concepts]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/concepts.md
[link-guide-usage]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/usage.md
[link-guide-cli]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/cli-contract.md
[link-guide-testing]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/testing.md
[link-guide-banned]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/banned-apis.md
[link-guide-platform]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/platform-notes.md
[link-guide-features]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/features.md
[link-guide-stability]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/stability.md
[link-security-model]: https://github.com/demaconsulting/FileScope/blob/main/docs/security_model/introduction.md
