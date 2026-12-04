# Command-Line Contract

A tool built on FileScope inherits the behavior in this chapter. The tool's own user guide refers to it and documents
only its own choices: its default excludes, which inputs are *required*, and where its configuration file is found.

## File-Access Options

Every DEMA Consulting tool that reads, lists, or writes files named by its user offers the same two options, with the
same names, values, defaults, and messages *(proposed; see the open decision on the shared link-policy option)*:

| Option | Values | Default | Meaning |
| --- | --- | --- | --- |
| `--file-access <mode>` | `follow`, `within`, `block` | `follow` | The link mode of the run (see *Link Modes*) |
| `--allow-root <folder>` | A folder; repeatable | Working folder and configuration folder | A root of the run |

The help text of every tool uses these lines:

```text
  --file-access <mode>   How links are treated: follow (default), within, or block
  --allow-root <folder>  A folder files may be in (repeatable; implies within)
```

The options behave as follows:

- `follow` is the default and keeps today's behavior: the tool acts with the permissions of the person who runs it.
- `--allow-root` alone implies `within`. A relative `--allow-root` is resolved against the working directory.
- With `within` or `block` and no `--allow-root`, the roots are the working directory and the folder of the
  configuration file.
- A `root:` key in a configuration file, or a `--dir`/`--root` option, moves the base of relative paths but never adds a
  root.
- Mode values are not case-sensitive. If the option is given twice, the last value wins.
- The values shipped earlier by DictionaryMark and CanvasNet are accepted as aliases for one major version: `any` means
  `follow`, `roots` means `within`, and `no-symlinks` and `roots,no-symlinks` mean `block`.
- Option mistakes are reported before any input is read.

Option mistakes produce these messages:

```text
Error: 'everything' is not a value of --file-access; use follow, within, or block.
Error: --allow-root cannot be used with --file-access follow.
Error: The folder 'build/out' of --allow-root does not exist.
```

## Relative Paths

- A path on the command line is relative to the working directory, or to the folder of the tool's `--dir`/`--root`
  option where it has one.
- A path or pattern inside a configuration file is relative to the folder of the file that contains it *(proposed)*.
  An included file's paths are relative to the included file.

## Patterns on the Command Line and in Configuration Files

- A command-line pattern may be relative or absolute.
- A configuration-file pattern or path must be relative: a fully qualified, drive, or network entry is an error,
  because a committed file that names `C:\` breaks every other machine *(proposed)*.
- Leading `..` segments are allowed and move the pattern's base; a `..` after a wildcard is an error *(proposed)*.
- Patterns given on the command line replace the configuration file's include patterns. The configuration file's
  exclude patterns still apply, except to files named literally on the command line *(proposed)*.

## Missing Inputs and Empty Patterns

- A literal path (one with no wildcard) that does not exist is an error *(proposed)*.
- A wildcard pattern that matches nothing prints a warning on the error stream *(proposed)*. A tool may mark an input
  as *required*, which makes zero matches an error, and documents which inputs are required.
- A folder that cannot be read during a walk is reported as a warning that names the folder; it never silently empties
  the result.

## Configuration Discovery

- A compliance tool reads the configuration file named by its option, otherwise the fixed file name in its working
  root, with no upward search *(proposed)*.
- A linter with per-file configuration searches upward from each file and stops at the repository root (the first
  folder that contains `.git`) *(proposed)*.
- With `--verbose`, a tool prints which configuration file it used and the folders it searched.

## Environment Variables in Paths

Keys that a tool documents as expandable accept `${NAME}`. An undefined or empty variable is an error, and `$${` writes
a literal `${` *(proposed)*. In the `within` and `block` modes, expansion in keys that name inputs, outputs, or roots is
refused, because the environment is not part of the configuration that was reviewed.

## Scratch Folders

A tool's temporary work, including its `--validate` self-test, uses a new folder under the system temporary folder,
readable only by the current user on Linux and macOS, and removes it afterwards. Only the files named by options such as
`--results` and `--log` are written to the working directory *(proposed)*.

## Outputs

- A missing parent folder of an output is created.
- An output is written to a temporary file in the same folder and then moved over the destination in one step, so a
  reader never sees a half-written file and a link or hard link at the destination is replaced, not written through
  *(proposed)*.
- In the contained modes, the output's folder is checked by walking it from a root, and the output must be under a root.

## Messages and Exit Codes

FileScope never ends the process. A tool prints each refusal as its normal error and uses its existing error exit code
(1 for DEMA Consulting tools). Each message is one line in US English. It names the input as the user wrote it and the
reason, and gives one fix where a fix exists:

```text
Error: Pattern 'C:docs/*.md' is drive-relative; write 'C:/docs/*.md' or a relative path.
Error: The path '../secret.txt' is outside the allowed folders; add --allow-root or use a path inside them.
Error: The path 'docs/shared' is a link, which --file-access block refuses; use --file-access within or name the target.
Error: The file 'docs/missing.md' does not exist.
Error: The file 'notes.md' has more than one hard link, which --file-access within refuses.
Warning: Pattern 'docs/**/*.md' matched no files.
Warning: The folder 'docs/private' could not be read: Access to the path is denied.
```

When the tool reports a reference found inside a file, the message starts with the location of the reference, for
example `Error: table job 2 ('../out/table.md'): ...`.
