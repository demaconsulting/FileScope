### ScopeOptions

#### Purpose

`ScopeOptions` (public, `src/DemaConsulting.FileScope/Policy/ScopeOptions.cs`, with `LinkMode` in `LinkMode.cs`) is the
caller's description of a scope, `ScopeAccess` names the access `Scope.Check` decides on, and `Durability` (0.2.0,
issue 33) says what an atomic write promises after a power loss. The defaults describe the trusted scope of a
command-line tool (decision C12) with durable writes.

#### Data Model

| Member | Type | Default | Description |
| --- | --- | --- | --- |
| `BaseDirectory` | `string` | required | The fully qualified base folder. |
| `LinkMode` | `LinkMode` | `Follow` | `Follow`, `Within`, or `Block`. |
| `Roots` | `IReadOnlyList<string>` | empty | Allowed roots (folders or files), relative to the base or absolute. |
| `DenyPatterns` | `IReadOnlyList<string>` | empty | Paths below a root never reached (C17); refused at `Follow`. |
| `ReadOnly` | `bool` | false | Refuse every change with `Denied` (a file root is read-only anyway). |
| `AllowHardLinks` | `bool` | false | Hard-linked names: reads, writes, deletions, moves (D2, G2, G3, G8). |
| `AcceptReducedGuarantees` | `bool` | false | Opt in to reduced guarantees (D5; threat model R11, R15). |
| `Durability` | `Durability` | `Durable` | `Relaxed` skips every flush of an atomic write (threat model R25). |

`ScopeAccess` is `Read` or `Write`. At `Follow` there is nothing for `AllowHardLinks` and `AcceptReducedGuarantees` to
decide (no hard-link rule, no roots to classify, no guarantee to reduce), so both are ignored there and never refused
(a caller that already passes them keeps working). `Durability` (declared in `ScopeOptions.cs` beside `ScopeAccess`) is
`Durable` (0,
the default: the content is flushed before the replacement and, on Linux and macOS, the folder after it, also after a
replacement at open or an exclusive creation, whose content the caller flushes) or `Relaxed` (nothing is flushed; the
replacement stays atomic). The values name what the caller gets, not which call is skipped, as
`LinkMode` does. The record is immutable (`init` properties) and compares by value; `with` copies it with changes. The
`init` accessors of `Roots` and `DenyPatterns` copy the given collection into a private nested `StringList` (a
`ReadOnlyCollection<string>` over a private array), also when `with` sets it, so a caller that changes its array or list
afterwards does not change the options, and a cast to `IList<string>` cannot change them (`NotSupportedException`).
`StringList` overrides `Equals` (ordinal, in order) and `GetHashCode`, so the record's synthesized equality, which
compares each field with its default equality comparer, treats options with equal roots and equal patterns as equal
without a hand-written record equality that could miss a property added later. A null `Roots` or `DenyPatterns` throws
`ArgumentNullException` when it is set; null elements are copied and refused by `Scope.Create`. The type of a pattern is
`string`, not `GlobPattern`, so the options stay a value that compares, copies, and can be loaded from configuration;
compile errors surface from `Scope.Create` like every other option.

A deny pattern is a FileScope glob (`GlobPattern`) written relative to a root with `/` as the separator, matched
ignoring case with brace alternatives expanded, anchored to the deepest root that grants the access; `DenyRules`
compiles and applies it (see *DenyRules*). The options only carry the text; `Scope.Create` refuses them at the follow
mode and validates them before any root is opened.

#### Key Methods

None: the options are validated by `Scope.Create`.

#### Error Handling

A null `Roots` or `DenyPatterns` throws `ArgumentNullException` when it is set; `Scope.Create` refuses every other
invalid value (a root that is neither a regular file nor a folder, or does not exist, with `NotFound`; non-empty deny
patterns at `Follow` with `InvalidOption`; an empty, malformed, rooted, drive, or `..`-leading pattern with
`InvalidPattern`; a null pattern with `ArgumentNullException`).

#### Dependencies

`LinkMode` only (`Durability` and `ScopeAccess` are declared in the same file).

#### Callers

`Scope` (`Create`, `Trusted`, `Contained`) and every caller that builds a scope.
