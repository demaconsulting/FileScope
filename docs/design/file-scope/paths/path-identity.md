### PathIdentity

![Paths Structure](PathsView.svg)

#### Purpose

`PathIdentity` is the single rule FileScope uses to decide whether two paths name the same entry (decision C1: path
identity follows the operating system). Windows and macOS file systems ignore case and Linux file systems do not;
macOS file systems also ignore the Unicode normalization form of a name. Using one comparer for every equality,
dictionary key, containment test, and deduplication removes the conflicting case rules found across the consuming
tools. Glob matching has its own case option (also decision C1) and does not use this rule. The source is
`src/DemaConsulting.FileScope/Paths/PathIdentity.cs`.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Comparer` | public static `StringComparer` | The comparer of the current operating system, created once |
| `Comparison` | public static `StringComparison` | The matching comparison, applied to prepared text |
| `IdentityRule` | internal enum | `Ordinal` (Linux), `IgnoreCase` (Windows), `IgnoreCaseNormalized` (macOS) |
| `IdentityRules.Current` | internal static `IdentityRule` | The rule of the operating system, selected once |

The rule of the current operating system is selected once from `OperatingSystem.IsWindows()` and
`OperatingSystem.IsMacOS()` and is fixed for the process. The internal methods take the rule as a parameter,
so all three rules are tested on every operating system. The class is stateless after initialization and
thread-safe.

#### Key Methods

##### ForRule(IdentityRule rule)

Returns `StringComparer.Ordinal` for `Ordinal`, `StringComparer.OrdinalIgnoreCase` for `IgnoreCase`, and a private
`NormalizedIgnoreCaseComparer` for `IgnoreCaseNormalized`. That comparer prepares both operands (null stays null) and
compares them with `OrdinalIgnoreCase`; `GetHashCode` hashes the prepared text, so a composed and a decomposed spelling
are equal and hash equally. `GetHashCode` throws `ArgumentNullException` for a null argument.

##### ComparisonFor(IdentityRule rule)

Returns `StringComparison.Ordinal` for `Ordinal` and `StringComparison.OrdinalIgnoreCase` for the other two rules. A
`StringComparison` cannot express Unicode normalization, so callers that compare with it under the macOS rule prepare
both strings first.

##### Prepare(string path, IdentityRule rule)

Returns the text in Unicode normalization form C under `IgnoreCaseNormalized` (only when it is not already
normalized) and the text unchanged under the other rules. The overload without a rule uses `IdentityRules.Current`. Text
that has no normalized form (an unpaired surrogate or U+FFFE) is returned unchanged, so preparing, comparing, and
hashing never throw for it (issue 44); on macOS such a name is compared as it is.

##### TryNormalize(string text, out string normalized)

Converts text to form C without throwing: true with the normalized text, or false (and the text unchanged) when the text
holds an unpaired surrogate or U+FFFE (`IndexOfInvalidCodePoint` finds the first, so the rule is the same on every
platform) or a code point that the runtime's normalization refuses with `ArgumentException` (the backstop). ASCII is
returned without a scan of the normalization tables. `PathKey.TryPrepare` and `PatternSplitter.Split` use it, so a
caller decides what an unnormalizable name means (a pattern is refused, a match is false, a decision on a name
refuses it).

#### Error Handling

N/A - the comparisons are total over non-null strings and raise no faults (text with no normalized form is compared as
it is); the only exception is the `ArgumentNullException` of `GetHashCode(null)`, which follows the `StringComparer`
contract and propagates to the caller.

#### Dependencies

N/A - `PathIdentity` uses only the .NET base class library (`StringComparer`, `String.Normalize`, and
`OperatingSystem`).

#### Callers

- *FsPath* - `IsUnder` (through `IsUnderNormalized`) and `GetOnDiskCase`
- Policy subsystem (`AccessEvaluator`, `RootSet`) - containment of written and real paths, root deduplication
- Primitives subsystem (`ManagedPrimitives`) - derives file identities from real paths under the platform rule
- External consumers - `Comparer` and `Comparison` are public for path dictionaries and equality in the tools
