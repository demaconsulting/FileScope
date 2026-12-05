# Usage

The examples in this chapter that use `Scope`, `PatternList`, or the command-line helper use the **planned API**; names
and signatures may change before the first release, and the FileScope Software Design document holds the current API
sketch. The `FsPath`, `PathIdentity`, and `PortableName` calls and the error types are available now.

## Resolving Command-Line Paths in a Tool

A command-line tool creates one scope for its run from its options. The command-line helper parses the shared options,
validates them before any input is read, and builds the scope:

```csharp
using DemaConsulting.FileScope;

var access = new FileAccessCommandLine();
foreach (var (option, value) in parsedOptions)
{
    if (access.IsOption(option))
    {
        access.Accept(option, value);   // throws PathException with a ready-to-print message
    }
}

var scope = access.CreateScope(
    workingDirectory: Environment.CurrentDirectory,
    configurationFolder: Path.GetDirectoryName(configFile));

var input = scope.Resolve(args[0]);     // relative to the working directory
```

Without options the scope is trusted (`follow`), which is the behavior of DEMA Consulting tools today.

## Selecting Files With Glob Patterns

```csharp
var patterns = PatternList.Of("docs/**/*.md", "!docs/generated/**");
patterns.Ignore(".git/**");

var result = scope.Glob(patterns);
foreach (var match in result.Matches)
{
    Console.WriteLine($"{match.RelativePath} (from {match.Pattern})");
}

foreach (var diagnostic in result.Diagnostics)
{
    Console.Error.WriteLine($"Warning: {diagnostic.Message}");
}
```

`Matches` is sorted and free of duplicates. `Diagnostics` reports patterns that matched nothing, folders that could not
be read, and links that were not entered.

## Matching Paths That Are Not on Disk

```csharp
var excluded = PatternList.Of("**/obj/**", "**/bin/**");
var kept = zipEntryNames.Where(name => !excluded.IsMatch(name));
```

## Reading Paths From a Configuration File

```csharp
var configFolder = Path.GetDirectoryName(configPath)!;
var includes = config.Includes.Select(entry => FsPath.Join(configFolder, entry));   // refuses rooted entries
var expanded = VariableExpander.Expand(config.OutputPath, Environment.GetEnvironmentVariable);
```

`FsPath.Join` keeps every segment and refuses a later segment that is fully qualified, drive-relative, or root-relative,
so a configuration entry can never silently replace the base.

## Writing a Report

```csharp
scope.WriteAllText("reports/summary.md", markdown);
```

The parent folder is created when it is missing, and the report replaces the destination in one step.

## Fixing a File in Place

```csharp
var original = scope.ReadAllBytes("docs/guide.md");
var fixedText = Formatter.Fix(original);
scope.ReplaceInPlace("docs/guide.md", expectedOriginal: original, content: fixedText);
```

The file a link points to is rewritten, its attributes are kept, and the call fails with the `Changed` fault if the
file changed after it was read.

## Guarding Tools Called by a Language Model

An agent host creates a contained scope over the folders it grants, and turns refusals into results the model can act
on:

```csharp
var scope = Scope.Create(new ScopeOptions
{
    BaseDirectory = workspace,
    Roots = [workspace],
    LinkMode = LinkMode.Block,
    DenyPatterns = [".git", "**/secrets/**"],
});

if (!scope.TryOpenRead(requestedPath, out var file, out var decision))
{
    return ToolResult.Refused(decision.Message);   // e.g. "The path '../x' is outside the allowed folders."
}

using (file)
{
    return ToolResult.Text(new StreamReader(file.Stream).ReadToEnd());
}
```

The decision is made on the file that was opened, so a link planted between the request and the open cannot redirect
the read.

## Creating a File That Must Not Exist Yet

```csharp
using var stream = scope.CreateNew("notes/today.md");   // fails if the file exists; no check-then-write
```

## Deleting a Folder Tree

```csharp
scope.DeleteTree("artifacts");   // removes links as links, never enters them
```

## Temporary Work

```csharp
using var scratch = ScratchDirectory.Create("reqstream-validate");
File.WriteAllText(FsPath.Join(scratch.Path, "input.yaml"), yaml);
```

The folder is created under the system temporary folder, readable only by the current user on Linux and macOS, and
removed when disposed.
