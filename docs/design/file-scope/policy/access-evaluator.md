### AccessEvaluator

#### Purpose

`AccessEvaluator` (internal, `src/DemaConsulting.FileScope/Policy/AccessEvaluator.cs`) is the single place where
FileScope decides whether a written path, a link met during a walk, or an opened entry is allowed. In the contained
modes it decides twice: once on the written path before any I/O, and again on the facts of the open handle, which makes
reads safe against links created or swapped after the first check. Deny patterns and read-only scopes arrive with the
planned `Scope` facade.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Roots` | `RootSet` | The scope's roots, link mode, base folder, and primitives. |
| `AllowHardLinks` | `bool` | True to allow files with more than one hard link in the contained modes (decision D2). |

The evaluator is immutable and thread-safe. Every method returns a `PathDecision` (allowed, or refused with a
`PathFault` and the path as the caller wrote it); none throws for a refusal.

#### Key Methods

**`CheckWritten(ParsedPath path, ResolvedPath? resolved, string input)`** - decides before any I/O, in this order:

1. In every mode, refuse a form the Paths subsystem marks as unusable (`DeviceNamespace`, `DriveRelative`,
   `RootRelative`) and an alternate data stream (`AlternateStream`).
2. In the follow mode, allow.
3. In the contained modes, refuse a short-name segment with `ShortName` and a trailing dot or space with `InvalidName`.
4. Refuse a network path not under a network root with `NetworkRefused`.
5. Refuse a path that resolves under no root (by either spelling, see `RootSet.RootFor`) with `OutsideRoots`; a
   `null` resolved path is under no root.

**`CheckLink(string input)`** - decides on a link met by `PathWalker`: refused with `LinkRefused` in block mode, allowed
(to be walked) in within mode. The follow mode never reaches it, because it opens by path.

**`CheckOpened(EntryFacts facts, string? realPath, HeldRoot? walkRoot, IReadOnlyList<string>? requested, OpenIntent
intent, string input)`** - decides on the facts of an open handle, in this order:

1. Kind against intent, in every mode: `ReadFile` and `WriteFile` need a regular file (`NotRegularFile` otherwise, since
   reading a device or pipe can block a tool forever); `ReadFolder` needs a folder (`NotFound` otherwise); `Facts`
   accepts any kind.
2. In the follow mode, allow.
3. The real path is *known* when it is not `null` and, for a file with more than one hard link, the primitives do not
   report hard-link real paths as ambiguous (macOS). A known real path under no root is refused with `OutsideRoots`;
   otherwise the check is walk-only, because the handle walk is the guarantee and the real path is defense in depth.
4. A network entry is refused with `NetworkRefused` unless the root of its real path (or the walk root) is a network
   root.
5. A regular file with more than one hard link opened as `ReadFile` or `WriteFile` is refused with `HardLinkRefused`
   unless `AllowHardLinks` is set.
6. In block mode, when the real path is known and lies below the walk root's real path, its segments must equal the
   requested segments ignoring case and Unicode normalization; otherwise `ShortName` (an alias reached the entry).

#### Error Handling

Refusals are returned as decisions; the caller (`PathWalker`) closes the handle and converts the decision to an
exception where its throwing form is used. Null required arguments throw `ArgumentNullException`. A real path that
cannot be parsed is treated as under no root by `RootSet.RootForRealPath`, so it is refused rather than allowed.

#### Dependencies

- `RootSet` and `HeldRoot` (roots, mode, rules, primitives' `HardLinkPathsAmbiguous`).
- **Paths** - `PathSyntax`, `PathNormalizer` (`FaultOf`, `CollapseSegments`), `PathIdentity`, `FsPath`, `IdentityRules`,
  `PathDecision`, `PathFault`, and `PathHazards`.
- **Primitives** - `EntryFacts`, `EntryKind`, and `OpenIntent`.

#### Callers

`PathWalker` calls all three methods. Later steps add `GlobEnumerator`, `TreeWalker`, the Writing units, and the `Scope`
facade, which reach entries through `PathWalker` and so through the same decisions.
