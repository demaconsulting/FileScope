# FileScope

[![GitHub forks][badge-forks]][link-forks]
[![GitHub stars][badge-stars]][link-stars]
[![GitHub contributors][badge-contributors]][link-contributors]
[![License][badge-license]][link-license]
[![Build][badge-build]][link-build]
[![Quality Gate][badge-quality]][link-quality]
[![Security][badge-security]][link-security]
[![NuGet][badge-nuget]][link-nuget]

FileScope is a dependency-free .NET library that gives tools, agent hosts and their tests one consistent,
safe way to work with the file system: globbing with link- and loop-aware traversal, path normalization and resolution
against an explicit base, an access policy that controls how symbolic links and junctions are treated, and safe output
writing. A planned companion testing package will provide temporary workspaces, fixture location and link factories.

FileScope is in early development: its design is approved, the path model is implemented, and the race-safe read
core of the access policy is implemented internally; globbing, writing, and the public scope API follow. The diagram
below shows the library in context:
command-line tools, agent hosts, and tests call it, and it reaches the file system through a handle-based operating
system layer.

![FileScope in context: command-line tools, agent hosts, and tests call the FileScope library, whose Paths, Glob,
Policy, Traversal, and Writing subsystems reach the file system through a handle-based Primitives layer; tests also use
the FileScope.Testing package][architecture]

## Features

Available now:

- **Path Handling**: Path joining, normalization, and resolution against an explicit base; lexical containment; the
  platform's path identity; portable names
- **No Dependencies**: No runtime dependencies beyond the .NET Base Class Library
- **Multi-Platform Support**: Builds and runs on Windows, Linux, and macOS
- **Multi-Runtime Support**: Targets .NET 10 and 11
- **xUnit v3**: Modern unit testing with xUnit framework version 3
- **Comprehensive CI/CD**: GitHub Actions workflows with quality checks and builds
- **Linting Enforcement**: LintMark, TextLint, and YamlLint enforced on every CI run
- **Continuous Compliance**: Compliance evidence generated automatically on every CI run, following
  the [Continuous Compliance][link-continuous-compliance] methodology
- **SonarCloud Integration**: Quality gate and security analysis on every build
- **Documentation Generation**: Automated build notes, user guide, code quality reports,
  requirements, justifications, and trace matrix
- **Requirements Traceability**: Requirements linked to passing tests with auto-generated trace matrix

Implemented internally, public with the scope API:

- **Access Policy**: The user chooses how symbolic links and junctions are treated (follow, within, or block)
- **Race-Safe Containment**: In the contained modes, decisions are made on the files actually opened, not on path text,
  and roots and the entries below them are accepted only on known local file systems unless reduced guarantees are
  accepted

Planned:

- **Globbing**: File matching with link- and loop-aware traversal
- **Safe Output Writing**: Outputs replaced in one step, never written through links or hard links
- **Testing Support**: A companion testing package with temporary workspaces, fixture location and link factories

## Installation

Install the library using the .NET CLI:

```bash
dotnet add package DemaConsulting.FileScope
```

## Usage

The path model is implemented: joining that never drops the base, resolution against an explicit base folder,
lexical containment, the platform's path identity, and portable names.

```csharp
using DemaConsulting.FileScope;

// Join refuses a rooted later segment instead of silently dropping the base (unlike Path.Combine)
var output = FsPath.Join(outputFolder, "reports", "summary.md");

// Resolve against the caller's base, never the process working directory
var input = FsPath.Resolve(configFolder, entry.Path);

// Zip-slip check for an untrusted archive entry: throws PathException with PathFault.Escapes
var target = FsPath.ResolveUnder(extractFolder, zipEntry.FullName);
```

The scope API that applies the link modes (`follow`, `within`, `block`) and roots to every read and write is designed
and its race-safe read core is implemented internally; the public `Scope` type comes next:

```csharp
// Planned API: a tool's run is trusted by default, contained when its user passes --file-access within or block
var scope = Scope.Trusted(Environment.CurrentDirectory);
var result = scope.Glob(PatternList.Of("docs/**/*.md", "!docs/generated/**"));
scope.WriteAllText("reports/summary.md", Summarize(result.Matches));
```

## Documentation

Generated documentation includes:

- **Build Notes**: Release information and changes
- **User Guide**: Comprehensive usage documentation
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

<!-- Badge References -->
[architecture]: https://raw.githubusercontent.com/demaconsulting/FileScope/main/docs/images/architecture.png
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
[link-contributing]: https://github.com/demaconsulting/FileScope/blob/main/CONTRIBUTING.md
