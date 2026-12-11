# Banned APIs

An adopting tool is only as safe as its least careful file access: one `File.ReadAllText` or `Path.Combine` with an
untrusted segment bypasses the scope. FileScope ships a banned-API list that makes the compiler report every use of the
`System.IO` file-system APIs that FileScope replaces, so new code cannot bypass FileScope by accident.

## Enabling the List

The list is a file in the package, and an MSBuild property adds it to your project. Reference the analyzer package
(FileScope does not add it as a dependency) and set the property:

```xml
<PropertyGroup>
  <FileScopeBannedApis>true</FileScopeBannedApis>
</PropertyGroup>

<ItemGroup>
  <PackageReference Include="Microsoft.CodeAnalysis.BannedApiAnalyzers" PrivateAssets="all">
    <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
  </PackageReference>
</ItemGroup>
```

The package's `buildTransitive` targets file adds `BannedSymbols.FileScope.txt` to the project's `AdditionalFiles` when
`FileScopeBannedApis` is `true`; the property is off by default. Every use of a banned symbol is then reported by the
analyzer's RS0030 rule, whose message names the replacement. A project that already has its own `BannedSymbols.txt`
keeps it: the analyzer reads every `BannedSymbols.txt` and `BannedSymbols.*.txt` file together.

## What Is Banned

Each entry gives the banned symbol, why, and the replacement:

- `File` (every member): bypasses the scope, the link policy, and the atomic replace; use the `Scope` reads and writes,
  `CreateNew`, `Delete`, and `FileExists`.
- `Directory` (every member): bypasses the scope, deletes through junctions, and creates unprotected temporary folders;
  use `Scope.List`, `Scope.Glob`, `Scope.FolderExists`, `Scope.DeleteTree`, and `ScratchDirectory`.
- `FileInfo`, `DirectoryInfo`, `FileSystemInfo`: report metadata without the scope's decision; use `Scope.GetInfo` and
  `Scope.TryGetInfo`.
- `FileStream`: opens by path without containment and can truncate a destination in place; use `Scope.OpenRead`,
  `Scope.OpenWriteAtomic`, `Scope.Write`, `Scope.CreateNew`, and `Scope.CreateOrReplace` (the replacement for the
  truncating open, `FileMode.Create`, as a log stream: it replaces the destination instead of writing through a link).
- `Path.GetFullPath` (both overloads): reads the working directory or resolves without a boundary; use `Scope.Resolve`
  or `FsPath.Resolve`.
- `Path.GetTempPath`, `Path.GetTempFileName`: shared, guessable temporary names; use `ScratchDirectory.Create`.
- `Path.Combine` (every overload): drops the base when a later segment is rooted; use `FsPath.Join`.
- `Path.Join` (every overload): keeps a rooted later segment, so it is not safe for untrusted segments; use
  `FsPath.Join`.
- `StreamReader` and `StreamWriter` constructors that take a path: open by path, bypassing the scope; open the stream
  with `Scope.OpenRead` or `Scope.Write` and wrap it in the reader or writer.

`FileSystemWatcher` is not banned. Link creation in tests is covered too: `File.CreateSymbolicLink` and
`Directory.CreateSymbolicLink` are banned with the rest of `File` and `Directory`, so a test creates links with
`ScratchDirectory.TryCreateLink` (see *Testing Code That Uses FileScope*). The list also contains a commented-out
entry for `Environment.CurrentDirectory`,
because the working directory is hidden state; remove the comment marks in a copy of the list if your tool should read
it only through `Scope.Trusted()`.

### Path.Join and Path.Combine

`Path.Combine` discards every earlier argument when a later one is rooted, which lets an untrusted segment replace its
base (the pattern CodeQL reports as `cs/path-combine`). `Path.Join` keeps all segments, but it accepts a rooted later
segment silently and builds a path from it that depends on the platform's path rules, so an absolute path from untrusted
input is not refused. `FsPath.Join` keeps every segment and refuses a rooted, drive-relative, or root-relative later
segment with a `PathException`. The list therefore bans both for adopters. FileScope's own repository bans only
`Path.Combine`, because its library and test code build paths from trusted segments only.

## Isolating a Gap

When something is not covered by FileScope yet, keep the exception in one small class and suppress the rule there, so
the rest of the project stays clean and the gap is easy to find and remove:

```csharp
#pragma warning disable RS0030 // Banned API: the one place that bypasses FileScope until it covers this case
internal static class FileScopeGaps
{
    public static void Example(string path) => System.IO.File.GetAttributes(path);
}
#pragma warning restore RS0030
```

Do not suppress the rule in the file-reading or file-writing code of the tool itself, and report a gap that other tools
will meet so FileScope can cover it.
