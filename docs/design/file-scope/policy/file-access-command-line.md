### FileAccessCommandLine

#### Purpose

`FileAccessCommandLine` (public, `src/DemaConsulting.FileScope/Policy/FileAccessCommandLine.cs`, 0.4.0, FileScope
issue 60) is the one parser, help text, message set, and content-scope factory of the shared file-access options
`--file-access` and `--allow-root`. Every DEMA Consulting tool that opens files named by documents or configuration
files calls it, so the values, defaults, conflicts, help lines, and messages are decided once and are identical across
tools (the user guide's *Command-Line Contract* is the contract it implements). The helper owns the message texts: a
tool prints them as they are.

The helper makes no security decision of its own and compares no path text to decide anything. It records the options,
and `Scope.Create` decides what a root is, which root lies inside which, which file systems are local, and which links
the mode refuses, on file identity (FileScope issues 54 and 59).

#### Data Model

One instance serves one run. It is mutable and **not thread-safe**: a tool parses its command line on one thread and
then shares the scope it creates.

| Member | Type | Description |
| --- | --- | --- |
| `ModeOption`, `RootOption` | `const string` | `--file-access` and `--allow-root`. |
| `HelpLines` | `IReadOnlyList<(string, string)>` | The two help lines, usage and description apart. |
| `Mode` | `LinkMode` | The last mode value; else `Within` with a root; else `Follow`. |
| `IsContained` | `bool` | `Mode` is `Within` or `Block`. |
| `Roots` | `IReadOnlyList<string>` | The `--allow-root` values as written (not trimmed or checked), in order. |

Private state: the explicit mode (`LinkMode?`, the last value wins), the list of roots, and the names that messages use
for the last mode value and for the first root. A name is the `source` given to `Accept`, or the option name, so
that a value from an environment variable is reported with the variable's name.

**Help lines.** The words are normative; the usage column has no indentation and no padding, and a tool pads it to its
own layout (the longer usage is 29 characters).

```text
--file-access <mode>           How files named by documents are opened: follow (default), within, or block
--allow-root <folder or file>  A folder or file those files may be in (repeatable; implies within)
```

**Legacy values.** The values of earlier tools are refused, never mapped (decision of 2026-12-29), because they are not
equivalent: the old `no-symlinks` refused links without confining files to roots, while `block` also confines. A value
is split at commas, each token is trimmed and compared ignoring case.

| Value (tokens) | Replacement named | Note added |
| --- | --- | --- |
| `any` | `follow` | none |
| `roots` | `within` | none |
| `no-symlinks` | `block` | `(block also keeps files inside the allowed roots)` |
| `roots,no-symlinks` or `no-symlinks,roots` | `block` | none |

Every other value, including an empty or blank value, `roots,roots`, `roots,`, and `any,roots`, is an unknown value
that only repeats what is valid.

#### Key Methods

- **`IsOption(argument)`** (static) - true for exactly `--file-access` and `--allow-root`, compared by ordinal
  comparison (case-sensitive). A form such as `--file-access=within` is not recognized; a tool that wants it splits it
  and calls `Accept`.
- **`MissingValue(option, source)`** (static) - builds, and does not throw, the `PathException` (`InvalidOption`) of an
  option without a value, so a tool whose parser finds the gap itself raises the identical message.
- **`Consume(args, index)`** - requires that `args[index]` is an option, takes `args[index + 1]` as its value whatever
  it looks like, calls `Accept`, and returns `index + 2`. Only the end of the list is a missing value; an argument that
  looks like another option is an ordinary value and is refused with the message of its own mistake (an invalid mode,
  or a root that does not exist).
- **`Accept(option, value, source)`** - one option and value, atomic (a refused value changes nothing):
  1. For `--allow-root`, a blank value is a missing value; otherwise the value is appended as written.
  2. For `--file-access`, the trimmed value is matched ignoring case against `follow`, `within`, and `block`; a match
     becomes the explicit mode (last wins). Otherwise the legacy table is consulted and the value is refused with the
     shared message, extended by the replacement when there is one.
- **`CreateContentScope(workingDirectory, sourceFiles)`** and **`CreateContentOptions(workingDirectory, sourceFiles)`**
  are the finish step, which a tool runs before it opens any input. Both run the same algorithm; the options variant
  returns the options of the chosen roots after disposing the scope that validated them, and a test seam takes the scope
  factory so a fault that a real machine cannot produce (a network share) can be injected. The algorithm:
  1. A null argument, or a null or empty `sourceFiles` entry, is an argument exception.
  2. **Conflict.** An explicit `follow` with at least one root is `InvalidOption` naming the first root's source and the
     mode's source, whatever the order of the options was; the decision is taken on the final state, so
     `--allow-root x --file-access follow --file-access within` is valid.
  3. **Follow.** The options hold only the working directory as the base, which is `Scope.Trusted(workingDirectory)`;
     the scope is created from them.
  4. **Explicit roots.** The options hold the base, the mode, and the roots as written; `sourceFiles` are ignored.
  5. **Default roots** (a contained mode and no root): see below.
  6. Every creation goes through one function that translates `NetworkRefused` (see *Error Handling*).

  The options never set `AcceptReducedGuarantees`, `AllowHardLinks`, or `ReadOnly`, and keep the default
  `Durability`.
- **`HelpLines`** (static) - the two help lines above.

**Default roots.** The roots are the working directory plus the folder of each source file, where a source file is a
file named on the command line that the tool reads as a document or configuration file (a file whose content names other
files). The algorithm collects the candidates first and creates the scope once:

1. The working directory is the first root. Its creation must succeed.
2. For each source file, its folder is found lexically (`FsPath.Resolve` of the file against the working directory,
   then of `..`). A folder whose text equals one already collected is skipped: this saves work and decides nothing,
   because a repeat would be harmless.
3. The scope is created once over the working directory plus every distinct folder, so the cost is that of one scope
   however many source files a document tool passes. A `NotFound` is blamed on a source file only when its
   `PathException.Input` is the folder of that file (the text is compared for the wording of the message, never for a
   decision); a missing working directory or any other root propagates unchanged.
4. When that creation is refused by the nesting rules (see below), the refusal does not say which folder to leave
   out, so the folders are added one at a time on top of the working directory: a folder refused by the nesting rules
   is skipped and the run goes on with the roots chosen so far; the previous scope is disposed when the next succeeds.
   Any other failure propagates. Only this case costs one scope per folder.
5. The scope that succeeded is the result; the options of the chosen roots describe the same run.

**Why a default root is skipped and not fatal.** The owner's rule is that a run must not fail only because one default
root lies inside another. `Scope.Create` opens a root that lies inside another through the outer one, under the link
mode, outer first whatever the order, and decides which root is inside which by the identity of the folders a root's
path passes, never by how the roots are spelled. A plain nested root therefore succeeds in both modes with no help
from the helper. A root that lies inside another **through a link** is refused by that walk (`LinkRefused` at `Block`,
`OutsideRoots` at `Within` when the link leaves every root, `MountCrossing`, or `InvalidOption`, which is also the
refusal of a root whose path cannot be traced), with the advice to
"name the root by its real path". That advice is wrong for a default root that the user never named, and failing the run
would turn a document in a folder behind a link into an error of the whole run. Skipping the folder only narrows what
the run may read, and it is fail-closed: a file in the skipped folder is judged by the roots that remain when it is
used, and is refused unless one of them contains it. The user who needs that folder names its real path with
`--allow-root`. The helper does not compare path text to find such a folder: the decision is the identity-based one of
`Scope.Create`, which is why the skip is "the creation was refused", not "the text is under another root".

#### Error Handling

All faults are the existing `PathException` and `PathAccessException` types with existing `PathFault` values; no new
fault exists. Messages are built by the exception constructors from the input, a reason, and one fix, and a tool prints
them after `Error: `. `name` is the `source` given to `Accept`, or the option name.

The messages, exactly (with the option name; see below for a `source`):

```text
Option value 'everything' is not valid; --file-access takes follow, within, or block.
Option value 'any' is not valid; --file-access takes follow, within, or block: write follow instead of any.
Option value 'roots' is not valid; --file-access takes follow, within, or block: write within instead of roots.
Option value 'no-symlinks' is not valid; --file-access takes follow, within, or block: write block instead of no-symlinks (block also keeps files inside the allowed roots).
Option value 'roots,no-symlinks' is not valid; --file-access takes follow, within, or block: write block instead of roots,no-symlinks.
Option value '--allow-root' is not valid; it cannot be used with --file-access follow.
Option value '--file-access' is not valid; it needs a mode: follow, within, or block.
Option value '--allow-root' is not valid; it needs a folder or file.
Path 'build/out' does not exist; pass an existing regular file or folder as a root.
Path '/work/cfg' does not exist; it is the folder of 'cfg/tool.yaml', which the command line names as a document or configuration file; check the path of that file.
Path '//server/share' is on a network share or a file system not known to be local; use a root on a local file system, or run with --file-access follow.
```

Where each is raised:

- The first five are raised by `Accept` for a mode value that is not valid: the first for any other value, the next
  four for a legacy value (`no-symlinks,roots` gets the message of `roots,no-symlinks`). They have the fault
  `InvalidOption` and name the value as written after trimming, so `' ROOTS '` is reported as `'ROOTS'`.
- The conflict is raised by the finish step with `InvalidOption`.
- The two missing-value messages are raised by `Consume` at the end of the list, by `Accept` for a blank root, and by
  `MissingValue`, with `InvalidOption`.
- The missing explicit root is the catalog's message of `Scope.Create` (`NotFound`) and never names the option.
- The missing folder of a source file (a default root the user never named) is raised by the finish step with
  `NotFound`: the message names the folder and the source file as given, because the catalog's "pass an existing
  ... as a root" would name a root the user never gave.
- The network message is the catalog's with the command-line fix instead of the catalog's, raised by the finish step
  (`NetworkRefused`).

With a `source`, `name` replaces the option in every message above except the missing-root one: for example
`Option value 'any' is not valid; CANVASNET_FILE_ACCESS takes follow, within, or block: write follow instead of any.`
The conflict message names the sources of the first root and of the last mode value, and the network message ends with
`or run with ` followed by the mode's name and `follow`.

**Argument errors** (programming mistakes of the tool, not user mistakes): `ArgumentNullException` for a null argument,
`ArgumentException` for an option that is neither of the two, a blank `source`, or a null or empty source file, and
`ArgumentOutOfRangeException` for an index outside the argument list.

**Propagated, unchanged.** Everything `Scope.Create` raises: `NotFound` for a root that does not exist or is neither a
regular file nor a folder (the message is the catalog's `NotARootHint`, and the root is named as written),
`Unsupported` for a relative working directory or a platform without race-safe operations (a contained scope fails
closed and the helper never accepts reduced guarantees), the nesting faults for **explicit** roots that lie inside each
other through a link (the advice to name the real path is right for roots the user named), and the faults of
`FsPath.Resolve` for a source file whose path cannot be resolved.

**Translated.** `NetworkRefused` is rethrown as a `PathAccessException` with the same fault and input, the command-line
fix, and the original as the inner exception. The catalog's fix, "or accept reduced guarantees explicitly", cannot be
followed on a command line because no switch accepts reduced guarantees; the catalog text stays for library callers.

**Skipped.** Only a default root (never the working directory, never an explicit root) whose creation is refused with
`LinkRefused`, `OutsideRoots`, or `MountCrossing` (`PathAccessException`), or `InvalidOption` (`PathException`). These
are the only faults that opening a root inside another raises. A default root that fails for any other reason
(`NotFound` for a folder that does not exist, `NetworkRefused`, `Unsupported`, `ShortName`, `Changed`) propagates.

**Cleanup.** The finish step disposes every scope it replaces or abandons, and when a failure propagates, so no handle
leaks; `CreateContentScope` returns the last scope and its caller disposes it.

**Not at creation.** A hard-linked file is refused when it is used (`HardLinkRefused`, in `Within` and `Block`); the
helper only leaves `AllowHardLinks` false, so there is no way around it from the command line.

#### Dependencies

- `Scope` (`Scope.Create`, the single source of root, nesting, locality, and link decisions), `ScopeOptions`, and
  `LinkMode`.
- `PathException`, `PathAccessException`, and `PathFault` (Paths), whose constructors build the messages.
- `FsPath` (`Resolve`) to find the lexical folder of a source file.

#### Callers

Tools (PrintMark, DictionaryMark, CanvasNet, FileAssert, Ste100Mark, and SbomMark at their 0.4.0 upgrades), through the
public API; their argument parsers call `IsOption`, `Consume`, or `Accept`, and their startup calls
`CreateContentScope` before any input is opened. No unit of the library calls it.
