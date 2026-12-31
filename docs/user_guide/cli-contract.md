# Command-Line Contract

A tool built on FileScope inherits the behavior in this chapter. The tool's own user guide refers to it and documents
only its own choices: its default excludes, which inputs are *required*, and where its configuration file is found.

> **Status.** This chapter is the contract a tool follows. The helper that implements the file-access options below,
> `FileAccessCommandLine`, is part of the API from FileScope 0.4.0 (see *Using the Helper*). The helpers for
> *Configuration Discovery* (`ConfigLocator`) and *Environment Variables in Paths* (`VariableExpander`) are **planned
> and not part of the current API**. Until they exist, a tool implements those behaviors itself and builds its scope
> with `Scope.Trusted` or `Scope.Create`; the guarantees of the contained modes come from `Scope` and do not depend on
> those helpers.

**Minimum version.** The file-access options of this chapter apply from FileScope 0.4.0. A tool conforms when it
depends on FileScope 0.4.0 or later and parses the options with `FileAccessCommandLine`. Before that, a tool that
implements the options itself does not conform.

## File-Access Options

A tool that opens files named by content (documents or configuration files) offers the same two options, with the same
names, values, defaults, and messages. A tool that opens only files its user names, or its own state files, does not
offer them; ApiMark, PdfKit, and DocDown are such tools.

| Option | Values | Default | Meaning |
| --- | --- | --- | --- |
| `--file-access <mode>` | `follow`, `within`, `block` | `follow` | The link mode of the run (see *Link Modes*) |
| `--allow-root <folder or file>` | Folder or file; repeatable | Working and source folders | A root of the run |

The default roots of `--allow-root` are the working directory and the folders of the source files (see below).

The help text of every tool uses these lines. The words are normative; a tool pads the usage column to its own layout
(`FileAccessCommandLine.HelpLines` returns the two lines as usage and description):

```text
  --file-access <mode>           How files named by documents are opened: follow (default), within, or block
  --allow-root <folder or file>  A folder or file those files may be in (repeatable; implies within)
```

The options behave as follows:

- `follow` is the default and keeps today's behavior: the tool acts with the permissions of the person who runs it.
- Mode values are trimmed and not case-sensitive. If the option is given twice, the last value wins.
- `--allow-root` can be repeated. Alone, it implies `within`; with `block` it is valid; with an explicit
  `--file-access follow`, in either order, it is an error. The last mode value decides, so `--allow-root docs
  --file-access follow --file-access within` is valid.
- A relative `--allow-root` is resolved against the working directory. A root inside another root is reached through it
  under the link mode and never opened by its own path, so `--allow-root docs --allow-root docs/shared` is refused when
  the run starts if `docs/shared`
  is reached through a link that the mode refuses, however either root is spelled (name the real path; see *Concepts*,
  *Nested Roots*).
- A file named by `--allow-root` allows exactly that file and is always read-only: a write through it is refused with
  `Denied` (*a file root is read-only; add a folder root to write*), so an output needs a folder root; so is a write
  through a link whose target is that file. A value that does not exist, or that is neither a regular file nor a
  folder, is refused before any input is read with `NotFound` (*pass an existing regular file or folder as a root*; see
  *Concepts*, *File Roots*).
- With `within` or `block` and no `--allow-root`, the roots are the working directory, plus the folder of each file
  named on the command line that the tool reads as a document or configuration file (a file whose content names other
  files). Examples: DictionaryMark `--config`, CanvasNet inputs, PrintMark `--project` and its Markdown inputs,
  FileAssert and Ste100Mark `--config`, and SbomMark `--decoration`. A tool documents which of its inputs count; it
  gives them to the helper as the source files. A default root that lies inside another is never an error, and a default
  root reached through a link that the mode refuses is dropped, which only narrows what the run may read: a file there
  is refused when it is used, unless a remaining root contains it. The user names the real path with `--allow-root` to
  allow it.
- A `root:` key in a configuration file, or a `--dir`/`--root` option, moves the base of relative paths but never adds a
  root.
- The values shipped earlier by DictionaryMark and CanvasNet (`any`, `roots`, `no-symlinks`, and `roots,no-symlinks`)
  are refused with a message that names the replacement (`follow`, `within`, `block`, and `block`); they are never
  mapped. They are not equivalent to the replacements: the old `no-symlinks` refused links without confining files to
  the roots, while `block` also keeps files inside the allowed roots, and CanvasNet's `roots` accepted reduced
  guarantees silently, which `within` never does (see *Reduced Guarantees and Hard Links*).
- A missing value (the end of the arguments) and any other invalid value are refused with their own messages (see
  *File-Access Messages*).
- Option mistakes are reported before any input is read: values when the option is read, and roots when the helper
  creates the scope, which a tool does before it opens any input.

## Host Paths and Content Paths

The options judge only the paths that content names. A tool has two kinds of paths:

- **Host paths** are named on the command line: inputs, `--config`, `--project`, `--output`, `--log`, `--results`,
  themes, and similar. They are trusted: the tool reads and writes them through `Scope.Trusted` with the same base
  folder, and `--file-access` never judges them. The person who runs the tool names them, so a host output keeps
  `follow` semantics, and a link at its name is replaced as a name.
- **Content paths** are named by a document or a configuration file: references, includes, pictures, globs, and the
  inputs or outputs that a configuration file lists. The tool reads and writes them through the scope that
  `FileAccessCommandLine.CreateContentScope` creates. A link at a content output name follows the mode (see *Outputs*).

A `root:` key or a `--root`/`--dir` option still moves the base of relative paths and never adds a root.

## Reduced Guarantees and Hard Links

The contained modes (`within` and `block`) refuse, and no command-line option allows:

- a root, folder, or file on a network share or a file system not known to be local (`NetworkRefused`; the message
  tells the user to use a root on a local file system, or to run with `--file-access follow`);
- a platform without race-safe operations (`Unsupported`), because the contained modes fail closed there;
- a hard-linked content file (`HardLinkRefused`).

There is no command-line switch for any of them until a real user needs one. A user runs with `--file-access follow`
or moves the files. A scope that the user's `--file-access` selects never accepts reduced guarantees silently, so a
tool never reports a contained run that relied on name-based checks.

A tool's fixed internal hardening of host paths (for example ApiMark's output folder or SbomMark's package-cache reads)
is outside this contract: the tool documents and reports any reduced guarantees it accepts. The fix in the message
catalog for `NetworkRefused`, "or accept reduced guarantees explicitly", stays for callers of the library, who can set
`AcceptReducedGuarantees`; the helper replaces it, for the scopes it creates, with the fix a command-line user can
follow.

## File-Access Messages

The helper owns the texts below; a tool does not word them itself. Each line is `Error: ` plus the message the helper
raises, as a `PathException` or `PathAccessException` with the fault shown in the text that follows:

```text
Error: Option value 'everything' is not valid; --file-access takes follow, within, or block.
Error: Option value 'any' is not valid; --file-access takes follow, within, or block: write follow instead of any.
Error: Option value 'roots' is not valid; --file-access takes follow, within, or block: write within instead of roots.
Error: Option value 'no-symlinks' is not valid; --file-access takes follow, within, or block: write block instead of no-symlinks (block also keeps files inside the allowed roots).
Error: Option value 'roots,no-symlinks' is not valid; --file-access takes follow, within, or block: write block instead of roots,no-symlinks.
Error: Option value '--allow-root' is not valid; it cannot be used with --file-access follow.
Error: Option value '--file-access' is not valid; it needs a mode: follow, within, or block.
Error: Option value '--allow-root' is not valid; it needs a folder or file.
Error: Path 'build/out' does not exist; pass an existing regular file or folder as a root.
Error: Path '/work/cfg' does not exist; it is the folder of 'cfg/tool.yaml', which the command line names as a document or configuration file; check the path of that file.
Error: Path '//server/share' is on a network share or a file system not known to be local; use a root on a local file system, or run with --file-access follow.
```

The first message is for any other value, and the next four are for the legacy values (`no-symlinks,roots` gets the
message of `roots,no-symlinks`). These, the conflict, and the two missing-value messages have the fault
`InvalidOption`. A missing root has the fault `NotFound`, and a root on a network share has `NetworkRefused`. The
missing-root message names the root as the user wrote it. When the missing folder is a default root, the folder of a
source file the user never named as a root, the `NotFound` message names that folder and the source file, and does not
suggest a root.

- **Printing.** A tool prints the message as is, after `Error: `. A tool whose errors carry a code may put the code
  before the message (`Error: usage-error: Option value ...`), but it must not reword the message or split it into a
  separate hint line.
- **Source form.** When a value does not come from the option itself, the tool names where it came from, and the message
  names that source instead of the option. A tool that reads the mode from an environment variable passes its name:
  `Option value 'any' is not valid; CANVASNET_FILE_ACCESS takes follow, within, or block: write follow instead of any.`
  The same substitution applies to the conflict, the missing-value, and the network messages.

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
- A content output is written through the scope of the run (see *Host Paths and Content Paths*), which checks its folder
  by walking it from a root and refuses an output that is under no root in the contained modes. A host output is trusted
  and is not judged by `--file-access`.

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
example `Error: table job 2 ('../out/table.md'): ...`. A tool does not reword the messages of the file-access options
(see *File-Access Messages*): the helper owns their texts.

## Using the Helper

`FileAccessCommandLine` (namespace `DemaConsulting.FileScope`, from 0.4.0) is the one implementation of this contract.
A tool does not parse the options itself, and does not word their messages:

```csharp
// In a tool's argument parser
var access = new FileAccessCommandLine();
for (var i = 0; i < args.Length;)
{
    if (FileAccessCommandLine.IsOption(args[i]))
    {
        i = access.Consume(args, i);        // throws PathException with the shared message
        continue;
    }

    i = ParseOwnOption(args, i);
}

// Before any input is read
using var host = Scope.Trusted();                                   // command-line paths
using var content = access.CreateContentScope(host.BaseDirectory, [configPath]); // document-named paths

// Help
foreach (var (usage, description) in FileAccessCommandLine.HelpLines)
{
    Console.WriteLine($"  {usage,-30} {description}");
}

// Pandoc filter (CanvasNet): same values and messages, naming the variable
access.Accept(
    FileAccessCommandLine.ModeOption,
    Environment.GetEnvironmentVariable("CANVASNET_FILE_ACCESS")!,
    "CANVASNET_FILE_ACCESS");
```

The contract for the tool:

- It passes every file named on the command line that it reads as a document or configuration file as a source file
  (`configPath` above), because their folders are the default roots of the contained modes.
- It calls `CreateContentScope` before it opens any input, so that every mistake is reported first, and disposes the
  scope when the run ends. A tool that needs other settings (`ReadOnly`, for example) calls `CreateContentOptions` and
  builds the scope from the options with `with`; it never sets `AcceptReducedGuarantees` or `AllowHardLinks` on them.
  The same holds for `DenyPatterns` of a tool that must withhold parts of a root (there is no command-line option for
  them): set them only when the link mode is not `follow`, because a scope refuses deny patterns at `follow`.
- It reads and writes host paths through `Scope.Trusted` and content paths through the content scope (see *Host Paths
  and Content Paths*).
- It prints the help lines of `HelpLines` and the messages of the helper as they are (see *File-Access Messages*).
- A tool whose parser finds a missing value itself raises `FileAccessCommandLine.MissingValue(option)`, which builds
  the same message.
