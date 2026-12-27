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
| `Roots` | `IReadOnlyList<string>` | empty | Allowed roots, folders or files, relative to the base or absolute. |
| `ReadOnly` | `bool` | false | Refuse every change with `Denied`; a file root is always read-only. |
| `AllowHardLinks` | `bool` | false | Read hard-linked files in the contained modes (D2); a file root is exempt. |
| `AcceptReducedGuarantees` | `bool` | false | Opt in to reduced guarantees (D5; threat model R11, R15). |
| `Durability` | `Durability` | `Durable` | `Relaxed` skips every flush of an atomic write (threat model R25). |

`ScopeAccess` is `Read` or `Write`. A root is an existing folder or an existing regular file, and `Roots` is copied when
set (see below). `Durability` (declared in `ScopeOptions.cs` beside `ScopeAccess`) is `Durable` (0,
the default: the content is flushed before the replacement and, on Linux and macOS, the folder after it, also after a
replacement at open or an exclusive creation, whose content the caller flushes) or `Relaxed` (nothing is flushed; the
replacement stays atomic). The values name what the caller gets, not which call is skipped, as
`LinkMode` does. The record is immutable (`init` properties) and compares by value; `with` copies it with changes. The
`init` accessor of `Roots` copies the given collection into a private nested `RootList` (a `ReadOnlyCollection<string>`
over a private array), also when `with` sets it, so a caller that changes its array or list afterwards does not change
the options, and a cast to `IList<string>` cannot change them (`NotSupportedException`). `RootList` overrides `Equals`
(ordinal, in order) and `GetHashCode`, so the record's synthesized equality, which compares each field with its default
equality comparer, treats options with equal roots as equal without a hand-written record equality that could miss a
property added later. A null `Roots` throws `ArgumentNullException` when it is set; null elements are copied and refused
by `Scope.Create`.

#### Key Methods

None: the options are validated by `Scope.Create`.

#### Error Handling

A null `Roots` throws `ArgumentNullException` when it is set; `Scope.Create` refuses every other invalid value (a root
that is neither a regular file nor a folder, or does not exist, with `NotFound`). Roots are plain path text: whether a
root is a folder or a file is decided from what it is when the scope is created, so the options carry no flag for it and
the public surface is unchanged.

#### Dependencies

`LinkMode` only (`Durability` and `ScopeAccess` are declared in the same file).

#### Callers

`Scope` (`Create`, `Trusted`, `Contained`) and every caller that builds a scope.
