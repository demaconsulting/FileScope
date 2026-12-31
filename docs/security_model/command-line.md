# The Command-Line Contract

The levels of this document reach a user of a command-line tool through one contract. Every DEMA Consulting tool that
opens files named by documents or configuration files offers the same two options, with the same names, values,
defaults, and messages, and one helper in the library, `FileAccessCommandLine`, implements them so that the tools cannot
drift apart. This section summarizes the contract. The authority is the *Command-Line Contract* chapter of the FileScope
User Guide, which is also published as REF-1.

## The Two Options

| Option | Values | Default | Level or root |
| --- | --- | --- | --- |
| `--file-access <mode>` | `follow`, `within`, `block` | `follow` | `Follow`, `Within`, or `Block` of section 3 |
| `--allow-root <folder or file>` | A folder or a file; repeatable | Working and source folders | A root of the run |

- The default of a tool is `follow`, which keeps the behavior that command-line tools had before the contract: the tool
  acts with the permissions of the person who runs it. This is the *tool's* default for the sake of compatibility. The
  default of a contained scope created in code is `Block`.
- Mode values are trimmed and not case-sensitive, and the last value wins.
- `--allow-root` alone implies `within`. With `block` it is valid, and with an explicit `follow`, in either order, it is
  an error, because `Follow` has no roots.
- A file named by `--allow-root` allows exactly that file and is always read-only, so an output needs a folder root.
- A root inside another root is opened through it under the level, so `--allow-root docs --allow-root docs/shared` is
  refused when the run starts if `docs/shared` is reached through a link that the level refuses. The user names the real
  path.
- A value that does not exist, or that is neither a regular file nor a folder, is refused before any input is read.

## What a Tool Inherits

- **Default roots.** At `within` or `block` without `--allow-root`, the roots are the working directory plus the folder
  of each file named on the command line that the tool reads as a document or configuration file. A default root that
  lies inside another is never an error, and a default root that the level refuses is dropped, which only narrows what
  the run may read.
- **Host paths and content paths.** The options judge only content paths (section 2). A tool reads and writes host paths
  through a trusted scope and content paths through the scope that `FileAccessCommandLine` creates, and `--file-access`
  never judges a host path.
- **No opt-ins from the command line.** The helper never sets `AllowHardLinks` or `AcceptReducedGuarantees`. A root or
  file system that is not local is refused with `NetworkRefused` and a message that tells the user to use a root on a
  local file system or to run with `--file-access follow`, and a hard-linked content file is refused when it is used. A
  contained run therefore never relies on name-based checks without saying so (section 5).
- **The refusals of the level.** A tool at `block` meets every row of the staircase: a link is `LinkRefused`, a
  `DeleteTree` of a tree that holds a link is `LinkRefused` before anything is removed, and a write at a link name is
  refused. At `within` a write at a link replaces the target when it is under a folder root, and at `follow` it replaces
  the name, as before.
- **The messages.** One catalog words every refusal, and a tool prints a message as it is, optionally after `Error: `.
  The messages of the options themselves are owned by the helper, and a tool does not reword them. A legacy value that
  an older tool shipped (`any`, `roots`, `no-symlinks`, `roots,no-symlinks`) is refused with a message that names its
  replacement, never silently mapped, because the old values were not equivalent to the new ones.

## Where the Contract Meets the Model

The contract is deliberately small. It offers three values and a list of roots, and no switch for hard links or reduced
guarantees until a real user needs one: a user who needs them runs with `--file-access follow` or moves the files.
There is no command-line option for deny patterns either. A tool that must withhold parts of a root sets deny patterns
itself, in code, and only when the level is not `follow`, since a scope refuses them at `Follow`. A tool that needs a
level that the contract does not offer is a host with its own scope, and it follows the model of this document directly.
