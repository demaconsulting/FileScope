### ScopeOptions

#### Purpose

`ScopeOptions` (public, `src/DemaConsulting.FileScope/Policy/ScopeOptions.cs`, with `LinkMode` in `LinkMode.cs`) is the
caller's description of a scope, and `ScopeAccess` names the access `Scope.Check` decides on. The defaults describe the
trusted scope of a command-line tool (decision C12).

#### Data Model

| Member | Type | Default | Description |
| --- | --- | --- | --- |
| `BaseDirectory` | `string` | required | The fully qualified base folder. |
| `LinkMode` | `LinkMode` | `Follow` | `Follow`, `Within`, or `Block`. |
| `Roots` | `IReadOnlyList<string>` | empty | Allowed roots, relative to the base or fully qualified. |
| `ReadOnly` | `bool` | false | Refuse every change with `Denied`. |
| `AllowHardLinks` | `bool` | false | Read files with more than one hard link in the contained modes (D2). |
| `AcceptReducedGuarantees` | `bool` | false | Opt in to reduced guarantees (D5; threat model R11, R15). |

`ScopeAccess` is `Read` or `Write`. The record is immutable (`init` properties) and compares by value; `with` copies it
with changes.

#### Key Methods

None: the options are validated by `Scope.Create`.

#### Error Handling

None in the unit; `Scope.Create` refuses invalid values.

#### Dependencies

`LinkMode` only.

#### Callers

`Scope` (`Create`, `Trusted`, `Contained`) and every caller that builds a scope.
