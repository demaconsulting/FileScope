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

## Features

- 🧭 **Path Model**: Join, normalize, and resolve against an explicit base, never the working directory
- 🔗 **Link Policy**: Choose how symbolic links and junctions are treated: `follow`, `within`, or `block`
- 🔒 **Race-Safe Containment**: Contained scopes check the handle they opened, not the path text
- 💾 **Atomic Outputs**: Writes replace the destination in one step, never through a link or hard link
- ✨ **Exclusive Creation**: `CreateNew` fails if the name exists, with no check-then-write gap
- 🪢 **Hard-Link Refusal**: Contained scopes won't read, rewrite, or report on a hard-linked file unless allowed
- 🚧 **Fails Closed**: Contained scopes refuse network and unknown file systems unless you accept less
- ⚠️ **Reduced-Guarantee Reports**: With that opt-in, no operation loses a guarantee without a report
- 🚦 **Decisions Without Exceptions**: `Try` forms of reads, writes, lists, and deletes return the fault
- 🧩 **No Dependencies**: Adds no runtime package dependencies to your application
- 🖥️ **Cross-Platform**: Runs on Windows, Linux, and macOS
- 🛡️ **Continuous Compliance**: CI generates evidence using [Continuous Compliance][link-continuous-compliance]

Planned: glob patterns with recursive traversal, folder-tree deletion and in-place rewriting, scratch folders, the
shared command-line options, and the `DemaConsulting.FileScope.Testing` package (see the [User Guide][link-guide]).

## Installation

Requires .NET 10 or later.

```bash
dotnet add package DemaConsulting.FileScope
```

## Getting Started

```csharp
using DemaConsulting.FileScope;

// A command-line tool: a trusted scope follows links and resolves paths against its base folder
using var scope = Scope.Trusted(Environment.CurrentDirectory);
var text = scope.ReadAllText("docs/input.md");
scope.WriteAllText("reports/summary.md", text);   // atomic replace; missing folders are created

// An agent host: contain the workspace, following links only when they stay inside it
using var workspace = Scope.Contained(workspaceFolder, ["."], LinkMode.Within);
if (!workspace.TryReadAllText(requestedPath, out var content, out var decision))
{
    Console.WriteLine($"Refused ({decision.Fault}): {decision.Message}");   // e.g. OutsideRoots, LinkRefused
}

// Paths: Join refuses a rooted later segment instead of silently dropping the base
var output = FsPath.Join(outputFolder, "reports", "summary.md");
```

## Learn More

The [User Guide][link-guide] covers everything else:

- [Concepts: scopes, roots, link modes, and local file systems][link-guide-concepts]
- [Usage examples for tools and agent hosts][link-guide-usage]
- [The command-line contract tools inherit][link-guide-cli]
- [The planned testing package][link-guide-testing]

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
[link-contributing]: https://github.com/demaconsulting/FileScope/blob/main/CONTRIBUTING.md
[link-guide]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/introduction.md
[link-guide-concepts]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/concepts.md
[link-guide-usage]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/usage.md
[link-guide-cli]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/cli-contract.md
[link-guide-testing]: https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/testing.md
