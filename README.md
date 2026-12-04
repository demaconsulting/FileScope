# FileScope

[![GitHub forks][badge-forks]][link-forks]
[![GitHub stars][badge-stars]][link-stars]
[![GitHub contributors][badge-contributors]][link-contributors]
[![License][badge-license]][link-license]
[![Build][badge-build]][link-build]
[![Quality Gate][badge-quality]][link-quality]
[![Security][badge-security]][link-security]
[![NuGet][badge-nuget]][link-nuget]

FileScope is a planned dependency-free .NET library that will give tools, agent hosts and their tests one consistent,
safe way to work with the file system: globbing with link- and loop-aware traversal, path normalization and resolution
against an explicit base, an access policy that controls how symbolic links and junctions are treated, and safe output
writing. A planned companion testing package will provide temporary workspaces, fixture location and link factories.

FileScope is in early development: its design is being prepared, and the package currently contains only a
placeholder unit carried over from the project template.

The diagram below is a placeholder: replace its TODO boxes to show how an application calls your library's
subsystems, which inputs it takes, and which outputs it produces.

![Placeholder architecture diagram: replace the TODO boxes for your application, library subsystems, support units, dependencies, inputs, and outputs with the real ones][architecture]

## Features

None of these capabilities is available yet. FileScope is planned to provide:

- **Globbing**: File matching with link- and loop-aware traversal
- **Path Handling**: Path normalization and resolution against an explicit base
- **Access Policy**: Control over how symbolic links and junctions are treated
- **Safe Output Writing**: One consistent, safe way to write output files
- **Testing Support**: A companion testing package with temporary workspaces, fixture location and link factories
- **No Dependencies**: No runtime dependencies beyond the .NET Base Class Library
- **Multi-Platform Support**: Builds and runs on Windows, Linux, and macOS
- **Multi-Runtime Support**: Targets .NET Standard 2.0, .NET 8, 9, 10, and 11
- **xUnit v3**: Modern unit testing with xUnit framework version 3
- **Comprehensive CI/CD**: GitHub Actions workflows with quality checks and builds
- **Linting Enforcement**: LintMark, TextLint, and YamlLint enforced on every CI run
- **Continuous Compliance**: Compliance evidence generated automatically on every CI run, following
  the [Continuous Compliance][link-continuous-compliance] methodology
- **SonarCloud Integration**: Quality gate and security analysis on every build
- **Documentation Generation**: Automated build notes, user guide, code quality reports,
  requirements, justifications, and trace matrix
- **Requirements Traceability**: Requirements linked to passing tests with auto-generated trace matrix

## Installation

Install the library using the .NET CLI:

```bash
dotnet add package DemaConsulting.FileScope
```

## Usage

The FileScope API is being designed. Until it is implemented, the package contains only the placeholder `Demo`
class carried over from the project template:

```csharp
using DemaConsulting.FileScope;

var demo = new Demo();
var result = demo.DemoMethod("World"); // result = "Hello, World!"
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
