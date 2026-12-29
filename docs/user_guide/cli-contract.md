# Command-Line Contract

A tool built on FileScope inherits the behavior in this chapter. The tool's own user guide refers to it and documents
only its own choices: its default excludes, which inputs are *required*, and where its configuration file is found.

> **Status.** This chapter is the contract a tool follows. The helpers that implement it for a tool
> (`FileAccessCommandLine` for the options below, `ConfigLocator` for *Configuration Discovery*, and `VariableExpander`
> for *Environment Variables in Paths*) are **planned and not part of the current API**. Until they exist, a tool
> implements these behaviors itself and builds its scope with `Scope.Trusted` or `Scope.Create`; the guarantees of the
> contained modes come from `Scope` and do not depend on those helpers.

## File-Access Options

Every DEMA Consulting tool that reads, lists, or writes files named by its user offers the same two options, with the
same names, values, defaults, and messages:

| Option | Values | Default | Meaning |
| --- | --- | --- | --- |
| `--file-access <mode>` | `follow`, `within`, `block` | `follow` | The link mode of the run (see *Link Modes*) |
| `--allow-root <folder or file>` | Folder or file; repeatable | Working and configuration folder | A root of the run |

The help text of every tool uses these lines:

```text
  --file-access <mode>           How links are treated: follow (default), within, or block
  --allow-root <folder or file>  A folder or file that files may be in (repeatable; implies within)
```

The options behave as follows:

- `follow` is the default and keeps today's behavior: the tool acts with the permissions of the person who runs it.
- `--allow-root` alone implies `within`. A relative `--allow-root` is resolved against the working directory. A root
  inside another root is opened through it under the link mode, so `--allow-root docs --allow-root docs/shared` is
  refused when the run starts if `docs/shared` is reached through a link that the mode refuses, however either root is
  spelled (name the real path; see *Concepts*, *Nested Roots*).
- A file named by `--allow-root` allows exactly that file and is always read-only: a write through it is refused with
  `Denied` (*a file root is read-only; add a folder root to write*), so an output needs a folder root; so is a write
  through a link whose target is that file. A value that does
  not exist, or that is neither a regular file nor a folder, is refused before any input is read with `NotFound` (*pass
  an existing regular file or folder as a root*; see *Concepts*, *File Roots*).
- With `within` or `block` and no `--allow-root`, the roots are the working directory and the folder of the
  configuration file.
- A `root:` key in a configuration file, or a `--dir`/`--root` option, moves the base of relative paths but never adds a
  root.
- Mode values are not case-sensitive. If the option is given twice, the last value wins.
- The values shipped earlier by DictionaryMark and CanvasNet are accepted as aliases for one major version: `any` means
  `follow`, `roots` means `within`, and `no-symlinks` and `roots,no-symlinks` mean `block`.
- Option mistakes are reported before any input is read.

Option mistakes produce messages in the shared form (see *Messages and Exit Codes*), for example:

```text
Error: Option value 'everything' is not valid; --file-access takes follow, within, or block.
Error: Option value '--allow-root' is not valid; it cannot be used with --file-access follow.
Error: Path 'build/out' does not exist; check the folder named by --allow-root.
Error: Path 'build/dev' does not exist; pass an existing regular file or folder as a root.
```

## Relative Paths

- A path on the command line is relative to the working directory (`Scope.Trusted()` reads it once when the scope is
  created), or to the folder of the tool's `--dir`/`--root` option where it has one (`Scope.Trusted(folder)`).
- A path or pattern inside a configuration file is relative to the folder of the file that contains it.
  An included file's paths are relative to the included file.

## Patterns on the Command Line and in Configuration Files

- A command-line pattern may be relative or absolute.
- A configuration-file pattern or path must be relative: a fully qualified, drive, or network entry is an error,
  because a committed file that names `C:\` breaks every other machine.
- Leading `..` segments are allowed and move the pattern's base; a `..` after a wildcard is an error.
- Patterns given on the command line replace the configuration file's include patterns. The configuration file's
  exclude patterns still apply, except to files named literally on the command line.

## Missing Inputs and Empty Patterns

- A literal path (one with no wildcard) that does not exist is an error.
- A wildcard pattern that matches nothing prints a warning on the error stream. A tool may mark an input
  as *required*, which makes zero matches an error, and documents which inputs are required.
- A folder that cannot be read during a walk is reported as a warning that names the folder; it never silently empties
  the result. So is a link to a folder that a walk finds but does not enter (see *Glob Patterns*).

## Configuration Discovery

- A compliance tool reads the configuration file named by its option, otherwise the fixed file name in its working
  root, with no upward search.
- A linter with per-file configuration searches upward from each file and stops at the repository root (the first
  folder that contains `.git`).
- With `--verbose`, a tool prints which configuration file it used and the folders it searched.

## Environment Variables in Paths

Keys that a tool documents as expandable accept `${NAME}`. An undefined or empty variable is an error, and `$${` writes
a literal `${`. In the `within` and `block` modes, expansion in keys that name inputs, outputs, or roots is
refused, because the environment is not part of the configuration that was reviewed.

## Scratch Folders

A tool's temporary work, including its `--validate` self-test, uses a `ScratchDirectory`: a new folder under the system
temporary folder, readable only by the current user on Linux and macOS, removed afterwards without following links
(`DEMA_KEEP_TEMP=1` keeps it for inspection). Only the files named by options such as
`--results` and `--log` are written to the working directory.

## Outputs

- A missing parent folder of an output is created, also by an exclusive creation and a streaming write.
- An output is written to a temporary file in the same folder and then moved over the destination in one step, so a
  reader never sees a half-written file and the file is never written in place. A symbolic link or junction at the
  output name follows the mode: `follow` replaces the link name (as before), `within` replaces the file the link names
  when it is under an allowed folder root (the link stays, and the process needs write access to that file's folder),
  and `block` refuses the write with `LinkRefused`. A hard-linked output is refused in `within` and `block` (the
  shared contract has no switch to allow it, so a tool user has no opt-out) and has only its name replaced when the
  host allows hard links. A
  streamed output (`Scope.Write`, `Scope.OpenWriteAtomic`) does the same and replaces the destination only when it is
  committed; a failed write leaves the old content.
- In the contained modes, the output's folder is checked by walking it from a root, and the output must be under a root.

## Messages and Exit Codes

FileScope never ends the process. A tool prints each refusal as its normal error and uses its existing error exit code
(1 for DEMA Consulting tools). Each message is one line in US English: it names the input as the user wrote it, the
reason, and one fix where a fix exists. The text comes from one shared catalog, so the throwing and the `Try` form of an
operation, and every tool, report the same words. A tool prints the catalog message as is, optionally with an `Error: `
prefix and context of its own. The lines below are exactly `Error: ` plus the catalog's message for the fault (or
`Warning: ` plus the diagnostic's message for a glob warning):

```text
Error: Path 'C:docs/*.md' is drive-relative; write 'C:/docs/*.md' or a relative path.
Error: Path '../secret.txt' is outside the allowed roots; add a folder that contains it to the allowed roots.
Error: Path 'docs/shared/a.md' passes through the symbolic link or junction 'docs/shared' that the scope refuses; name the link's target directly or use a link mode that allows links.
Error: Path 'docs/missing.md' does not exist.
Error: Path 'notes.md' names a file with more than one hard link; copy the file instead of hard-linking it.
Warning: Pattern 'docs/**/*.md' matched nothing.
Warning: Path 'docs/private' could not be read: Access to the path is denied.
Warning: The link 'docs/shared' was not entered; links found during a walk are followed only with FollowLinks.
```

The guarantees a tool can rely on:

- `PathException` and `PathAccessException` carry the `Fault` (a stable code) and the `Input`, the path exactly as the
  caller wrote it; `PathDecision` carries the same two values and the same `Message`.
- A `LinkRefused` refusal also carries `LinkPath` (0.2.0): the refused link as the caller wrote it (`docs/shared` in the
  example above), never its target, or null when the link is not part of the written path.
- A missing entry throws `FileNotFoundException`, whose `FileName` is the path exactly as the caller wrote it and whose
  `Message` is the catalog text (`Path 'docs/missing.md' does not exist.`).
- A tool that wants its own wording wraps the exception and builds its message from `Fault` and `Input`; it keeps the
  original exception as the inner exception:

```csharp
catch (FileNotFoundException ex)
{
    throw new FileNotFoundException($"File not found: '{ex.FileName}'", ex.FileName, ex);
}
```

When the tool reports a reference found inside a file, the message starts with the location of the reference, for
example `Error: table job 2 ('../out/table.md'): ...`.
