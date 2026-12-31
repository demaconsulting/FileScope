### PathErrors

![Paths Structure](PathsView.svg)

#### Purpose

`PathErrors` defines the fault model shared by every FileScope subsystem: the `PathFault` codes, the two exception
types, the `PathDecision` value returned by decision-returning operations, and the message catalog that gives every
refusal one line of text. Keeping the text in one place guarantees that the throwing and the decision-returning form
of an operation report identical messages, so tools can print the message as their own error and agent hosts can pass
it to a language model. The source is `src/DemaConsulting.FileScope/Paths/PathErrors.cs`. `PathDiagnostic` (non-fatal
walk findings) is not part of this unit: it is part of the glob result of the Traversal subsystem.

#### Data Model

| Type | Kind | Description |
| --- | --- | --- |
| `PathFault` | public enum | `None` and one stable code per refusal, `Rooted` to `Hidden` (appended) |
| `PathException` | public class : `ArgumentException` | An invalid input: `Fault`, `Input`, `Hint` |
| `PathAccessException` | public class : `UnauthorizedAccessException` | An access refusal: `Fault`, `Input`, `Hint` |
| `PathDecision` | public readonly record struct | `IsAllowed`, `Fault`, `Input`, `Message`, `Hint`, reduced marker |
| `PathMessages` | internal static class | The message catalog |

`PathFault` values are part of the public contract: values may be added (`RemoteRefused`, `TooLarge`, `TooMany`, and
`Hidden` in 0.2.1), existing values are never renumbered or
removed. Both exception types and `PathDecision` are immutable. `Input` is the path as the caller wrote it (null is
reported as empty); `Hint` is the one fix in the message, or null. An allowed decision has `PathFault.None`, an empty
message, and no hint. `PathDecision` and `PathAccessException` also carry `LinkPath` (0.2.0, see
*PathDecision.LinkPath and RefuseLink*). Both exception types also have the internal member `ToDecision()` (see
*Exception Constructors*).

#### Key Methods

##### Exception Constructors

`PathException(fault, input, hint = null)` and `PathAccessException(fault, input, hint = null)` resolve the hint
through the catalog (the caller's hint, else the default fix of the fault) and build the message with
`PathMessages.Format`. The overloads with an `innerException` keep an operating-system error as the cause and use the
hint exactly as given. The constructors are public so that a host or adapter that applies its own refusal (for example
an agent-host name policy) can raise the same types with the same one-line message, and so that consumers' tests can
construct a refusal.

`ToDecision()` returns a refused `PathDecision` with the same fault, input, message, and hint. It is `internal`: the
decision-returning (`Try*`) forms use it to turn a caught refusal into their result, and those forms are the public
way to obtain a `PathDecision`. A caller that catches the exception already has `Fault`, `Input`, `Message`, and
`Hint`, so a public `ToDecision()` would only add a second public route to the same data.

##### PathDecision.Allow(input), PathDecision.Refuse(fault, input, hint = null)

`Allow` builds the allowed decision. `Refuse` resolves the hint and formats the message exactly as the exception
constructors do, so a refused decision equals `ToDecision()` of the matching exception.

##### PathDecision.ReducedGuarantees and WithReducedGuarantees(reduced)

`ReducedGuarantees` is an `init` property outside the positional parameters, so the deconstruction and the
constructor of the sketch are unchanged. It is true only on an allowed decision of a contained scope that accepted
reduced guarantees when the operation used a root, folder, or entry that is not on a known local file system, or the
name-based fallback (threat model R11 and R15). The internal `WithReducedGuarantees(reduced)` returns the decision
marked when it is allowed and `reduced` is true, and unchanged otherwise, so a refusal is never marked and a marker,
once set, is kept while the steps of one operation are combined. `Allow` and `Refuse` never set it.

##### PathDecision.LinkPath and RefuseLink(input, linkPath, hint = null)

`LinkPath` (0.2.0, issue 34) is an `init` property outside the positional parameters, like `ReducedGuarantees`, so the
shipped constructor, `Deconstruct`, and `Equals(PathDecision)` signatures are unchanged. It names the symbolic link or
junction of a `LinkRefused` refusal in the caller's own text: when set it is a prefix of `Input` that ends at a segment
boundary (`PathSyntax.PrefixThroughSegment`), equal to `Input` when the named entry itself is the link, and never a
link's target, so it discloses nothing the caller did not write. It is null for every other fault, an allowed decision,
and a link that cannot be named in the written text. The internal factory `RefuseLink` is the single source of a named
link refusal: it formats the message with the link path and sets the property, so the two always agree;
`RefuseLink(input, null)` equals `Refuse(LinkRefused, input)`.

**Equality decision.** The property is deliberately part of the synthesized equality, hash code, and `ToString` (as
`ReducedGuarantees` is), rather than excluded by a hand-written equality that could miss a property added later. It is
not breaking in practice: whenever the library sets it, the message names it too, so two library decisions that differ
only in `LinkPath` cannot occur. `ToString()` gains `LinkPath = ...`, a text change recorded in the changelog.

`PathAccessException` carries the same value in a public get-only `LinkPath`, set only by an internal constructor
`(fault, input, hint, linkPath, innerException)` that the public four-parameter constructor now chains to with a null
link path; `ToException()` uses it, so the throwing form has the same message and link path as the decision, and
`ToDecision()` returns it again.

##### PathDecision.RefuseUnreported(input)

Returns `Refuse(NetworkRefused, input, hint)` with a hint that names the `Try` form of the operation. A form whose
result cannot carry the marker (a plain `byte[]`, `string`, `bool`, `Stream`, or no result) refuses with it an
operation that ran with reduced guarantees in a scope that reports race safety, so no operation runs reduced without
a report. In such a scope only a folder or entry that is not local can reduce an operation, which is what
`NetworkRefused` names. The factory is the single source of the message, shared by `ParentWalker` and `Scope`.

##### PathDecision.ToException()

Maps a refused decision to the exception the throwing form raises: `NotFound` and `Hidden` become
`FileNotFoundException` (with the message and the input as file name), an input fault becomes `PathException`, and every
other fault becomes `PathAccessException` (with the decision's `LinkPath`). **Throws:** `InvalidOperationException` for
an allowed decision.

##### PathMessages.Format(fault, input, hint, linkPath = null)

Builds `{what}.` or `{what}; {hint}.`, where `{what}` names the fault with the input in single quotes, for example
`Path 'C:docs' is drive-relative; write 'C:/docs' or a relative path.` For `LinkRefused` with a link path `{what}` is
`Path 'docs/shared' is a symbolic link or junction that the scope refuses` when the link path equals the input and
`Path 'docs/shared/a.md' passes through the symbolic link or junction 'docs/shared' that the scope refuses` otherwise;
without one it is the earlier `passes through a symbolic link or junction` text. Every control character in the input
and the hint is replaced with `?`, so a newline in a file name cannot forge a second output line. The default fix of
`DriveRelative` is built from the input (a separator inserted after the drive designator).

##### Documented Error Guarantees

The catalog is the single source of every message, and what the user guide's command-line contract shows is what the
catalog produces: tools print `Error: ` followed by the message of the decision or the exception. The guarantees a tool
may rely on are these: a missing entry is a `FileNotFoundException` whose `FileName` is the input as written and whose
message is the catalog text of `NotFound` (see `PathDecision.ToException()`); every refusal exception and every
decision carries its `Fault` and its `Input` as written; the exception and the decision of one refusal have the same
message. The messages of the faults the contract shows (`DriveRelative`, `OutsideRoots`, `LinkRefused`, `NotFound`, and
`HardLinkRefused`) are verified verbatim, so a change of the catalog text that would make the documented lines wrong
fails a test.

##### PathMessages.IsInputFault(fault)

True for the faults that describe the written input: `Rooted`, `Escapes`, `DriveRelative`, `RootRelative`,
`DeviceNamespace`, `InvalidName`, `ReservedName`, `TooLong`, `AlternateStream`, `ShortName`, `Ambiguous`,
`UndefinedVariable`, `InvalidOption`, `Unsupported`, `NoMatch`, `Exists`, `InvalidPattern` (a malformed glob
pattern, whose message names a pattern rather than a path), and `RemoteRefused` (a reference with a remote scheme,
0.2.1). The others (`LinkRefused`, `HardLinkRefused`, `OutsideRoots`, `NetworkRefused`, `Denied`, `NotRegularFile`,
`NotFound`, `Changed`, `MountCrossing`, `NotEmpty`, `TooLarge`, `TooMany`, and `Hidden`) are access refusals, except
that `ToException()` reports `NotFound` and `Hidden` as a missing file. `MountCrossing` ("Path 'x' is on another
mounted file system than the folder that contains it") has
the hint "add the mounted folder to the allowed roots". `NotEmpty` (value 27, appended in 0.2.0: "Path 'x' is a folder
that is not empty") has the hint "delete its entries first or use DeleteTree"; it is reported by the safe deletion of an
empty folder. No earlier fault fits: `Exists` is an input fault whose text invites removing the entry, and `Changed`
invites a retry, which would loop on a folder that stays non-empty.

The four faults appended in 0.2.1 for the resource resolver keep the numbers 28 to 31 and add no behavior to any
existing fault. `RemoteRefused` (28, "Path 'x' is a remote reference that is never fetched"; hint "download the file and
reference it by a relative path") is the refusal of a reference with a remote scheme; no earlier fault fits, because
`Unsupported` has no fix and `NetworkRefused` names a network path, not a URL. `TooLarge` (29, "Path 'x' is larger than
the size limit") and `TooMany` (30, "Path 'x' is beyond the limit on the number of distinct resources") are refusals of
a resolver's limits; the hint of `TooLarge` is the size facts, given by the resolver, and `TooMany` has none. `Hidden`
(31, "Path 'x' was removed by an overlay layer") is an entry that a layer of an overlay masked on purpose; it appears
only between layers, an overlay reports it as `NotFound`, and a caller that meets it directly gets a
`FileNotFoundException` like a missing entry. A `PathFault` value is never renumbered, so a consumer that stores or
compares fault numbers is not affected.

#### Error Handling

This unit defines the error types and raises only `InvalidOperationException` from `ToException()` on an allowed
decision, a caller error. Every other unit detects its own faults and throws these types; nothing is caught here.

#### Dependencies

N/A - `PathErrors` uses only the .NET base class library (`ArgumentException`, `UnauthorizedAccessException`,
`FileNotFoundException`, `StringBuilder`).

#### Callers

- *PathSyntax*, *PathNormalizer*, *FsPath*, and *PortableName* - raise `PathException` and report `PathFault`
- Policy subsystem (`AccessEvaluator`, `PathWalker`, `RootSet`) - raise both exception types and return decisions
- External consumers - catch the exception types and read `PathDecision` from the decision-returning operations
