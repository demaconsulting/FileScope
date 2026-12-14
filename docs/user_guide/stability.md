# Release Status and the Path to a Stable Version

FileScope is in beta. Its versions are prerelease versions such as `0.1.0-beta.N`, and the public API may still change
between betas. No stable release is being cut yet; the next release is `0.1.0-beta.4`.

## Consequence for Packages That Depend on FileScope

NuGet refuses to pack a stable package that depends on a prerelease package: `dotnet pack` fails with `NU5104` ("A
stable
release of a package should not have a prerelease dependency"). A tool or library that depends on FileScope - for
example a dotnet tool - therefore has to stay a prerelease itself until FileScope ships a stable version. Plan the
adopter's release process for that: publish the adopter's prerelease versions, and move to stable versions only after
the dependency on FileScope is stable.

## Path to a Stable Version

A stable `0.1.0` or `1.0.0` is released when the public API settles:

- The public API of `Scope`, `FsPath`, `PathIdentity`, `FileId`, the glob types, the writing operations
  (`WriteFile`, `OpenWriteAtomic`, `CreateNew`, `DeleteTree`, `ScratchDirectory`) has no
  breaking change across one beta release.
- The first adopters (the PdfKit tool and the DEMA Consulting template repositories) have run on it without needing an
  API change.

The deferred items are additive and do not block a stable release: deny patterns (`ScopeOptions.DenyPatterns`), the
shared command-line options (`FileAccessCommandLine`), `ConfigLocator`, `VariableExpander`, and the in-place rewriter.
They are added in later releases without changing the existing API.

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
- **0.1.0-beta.4** (next): the crash-safe log stream `CreateOrReplace` and `TryCreateOrReplace`, the non-throwing
  existence checks `TryExists`, `TryFileExists`, and `TryFolderExists`, the scratch helpers `ScratchDirectory.Write`,
  `WriteText`, and `CreateFolder`, `ScratchDirectory.NativePathOf` for the platform's own naming rules, and the link
  fixtures for tests (`LinkKind`, `ScratchDirectory.TryCreateLink`, `CanCreateLink`, `IsLinkRequired`, `RequireLink`,
  and `LinkUnavailableException`). The link API is new in this release and may change before the stable release.

The release notes of each release list its changes in detail.
