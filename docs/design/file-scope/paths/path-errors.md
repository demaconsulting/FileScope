### PathErrors

![Paths Structure](PathsView.svg)

#### Purpose

`PathErrors` defines the fault model shared by every FileScope subsystem: the `PathFault` codes, the two exception
types, the `PathDecision` value returned by decision-returning operations, and the message catalog that gives every
refusal one line of text. Keeping the text in one place guarantees that the throwing and the decision-returning form
of an operation report identical messages, so tools can print the message as their own error and agent hosts can pass
it to a language model. The source is `src/DemaConsulting.FileScope/Paths/PathErrors.cs`. `PathDiagnostic` (non-fatal
walk findings) is not part of this unit yet; it arrives with the Traversal subsystem.

#### Data Model

| Type | Kind | Description |
| --- | --- | --- |
| `PathFault` | public enum | `None` and one stable code per refusal, from `Rooted` to `Unsupported` |
| `PathException` | public class : `ArgumentException` | An invalid input: `Fault`, `Input`, `Hint` |
| `PathAccessException` | public class : `UnauthorizedAccessException` | An access refusal: `Fault`, `Input`, `Hint` |
| `PathDecision` | public readonly record struct | `IsAllowed`, `Fault`, `Input`, `Message`, `Hint` |
| `PathMessages` | internal static class | The message catalog |

`PathFault` values are part of the public contract: values may be added, existing values are never renumbered or
removed. Both exception types and `PathDecision` are immutable. `Input` is the path as the caller wrote it (null is
reported as empty); `Hint` is the one fix in the message, or null. An allowed decision has `PathFault.None`, an empty
message, and no hint.

#### Key Methods

##### Exception Constructors

`PathException(fault, input, hint = null)` and `PathAccessException(fault, input, hint = null)` resolve the hint
through the catalog (the caller's hint, else the default fix of the fault) and build the message with
`PathMessages.Format`. The overloads with an `innerException` keep an operating-system error as the cause and use the
hint exactly as given. `ToDecision()` returns a refused `PathDecision` with the same fault, input, message, and hint.

##### PathDecision.Allow(input), PathDecision.Refuse(fault, input, hint = null)

`Allow` builds the allowed decision. `Refuse` resolves the hint and formats the message exactly as the exception
constructors do, so a refused decision equals `ToDecision()` of the matching exception.

##### PathDecision.ToException()

Maps a refused decision to the exception the throwing form raises: `NotFound` becomes `FileNotFoundException` (with the
message and the input as file name), an input fault becomes `PathException`, and every other fault becomes
`PathAccessException`. **Throws:** `InvalidOperationException` for an allowed decision.

##### PathMessages.Format(fault, input, hint)

Builds `{what}.` or `{what}; {hint}.`, where `{what}` names the fault with the input in single quotes, for example
`Path 'C:docs' is drive-relative; write 'C:/docs' or a relative path.` Every control character in the input and the
hint is replaced with `?`, so a newline in a file name cannot forge a second output line. The default fix of
`DriveRelative` is built from the input (a separator inserted after the drive designator).

##### PathMessages.IsInputFault(fault)

True for the faults that describe the written input: `Rooted`, `Escapes`, `DriveRelative`, `RootRelative`,
`DeviceNamespace`, `InvalidName`, `ReservedName`, `TooLong`, `AlternateStream`, `ShortName`, `Ambiguous`,
`UndefinedVariable`, `InvalidOption`, `Unsupported`, `NoMatch`, and `Exists`. The others (`LinkRefused`,
`HardLinkRefused`, `OutsideRoots`, `NetworkRefused`, `Denied`, `NotRegularFile`, `NotFound`, `Changed`) are access
refusals.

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
