### NativeComponent

![Paths Structure](PathsView.svg)

#### Purpose

`NativeComponent` is the one contract of a single native name component: the name that a policy decision is made on is
exactly the name that the operating system is asked to act on, or the operation is refused (decision A1, release gate
finding C1). A native call takes a name as text that the marshaller converts, and three conversions change the name: a
16-bit length wraps (a name of 32,779 UTF-16 code units had the length 22 and named the file called by its first 11 code
units), a NUL ends the string early, and an unpaired surrogate becomes U+FFFD, another name. The policy would then
decide on the name as written and the system would act on another entry. The source is
`src/DemaConsulting.FileScope/Paths/NativeComponent.cs`.

The unit is a lexical rule with no input or output, so it lives in the Paths subsystem, where the Policy subsystem can
apply it before it uses a name and the Primitives subsystem can apply it again before it sends one. It is a function
from the name and the rules to a fault, not a wrapper type: `IFileSystemPrimitives` takes plain strings in about twenty
five parameters and has several test doubles, so one validating function at every boundary guarantees the rule without
changing every caller. Stateless and thread-safe.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `NameUse` | internal `enum` | `Existing` (looked up, opened, removed) or `New` (created, rename target) |
| `MaxNameUnits` | internal `const int` | 255, the longest Windows component in UTF-16 code units |
| `MaxNameBytes` | internal `const int` | 255, the longest Linux or macOS component in UTF-8 bytes |
| `MaxUnicodeStringBytes` | internal `const int` | 65,534, the largest even 16-bit `UNICODE_STRING` byte length |
| `MaxFullPathUnits` | internal `const int` | 32,767, the longest Windows path in its extended form |

#### Key Methods

##### Check(name, rules, use)

Returns `PathFault.None`, `InvalidName`, or `TooLong`. A name is refused when it is empty, `.`, or `..`; contains NUL or
a separator (`/` under both rule sets, `\` under the Windows rules); under the Windows rules contains `:` (an
alternate-stream selector) or one of `* ? " < > |`; under the Linux and macOS rules is not valid UTF-8 text (an unpaired
surrogate, which the marshaller would send as U+FFFD) or is longer than 255 UTF-8 bytes; or under the Windows rules is
longer than 255 UTF-16 code units (`TooLong`). A Windows name is otherwise any sequence of code units, as NTFS stores it
(an unpaired surrogate is a legal name, issue 44) and is sent as it is. A `New` Windows name is stricter: no character
below U+0020 and no trailing dot or space, which Win32 path handling removes silently. An `Existing` name may end with a
dot or space, because every NT call is literal and a stored name can have that shape. **Throws:**
`ArgumentNullException` for a null name or rules.

##### Require(name, rules, use)

Calls `Check` and returns the same instance, or throws `PathException` carrying the fault, the name as input, and a fix
(`TooLong` uses the catalog's default fix). The primitives call it at the entry of every name call.

##### CheckRelativePath(relative, rules)

For a relative path that is sent to the kernel as one string (the `openat2` fast path of Linux and the
`O_NOFOLLOW_ANY` open of macOS): refuses an empty path, a leading `/`, an empty component, a `.` or `..` component, and
any component that `Check` refuses as an `Existing` name. The kernel resolves every component of the string, so one that
was not decided on would be acted on; the platform implementations defer such a path to the component walk, which
checks each name.

##### CheckFullPath(path, rules) and RequireFullPath(path, rules)

For a fully qualified path that is sent as one string (`OpenRoot`, `OpenForFacts`): refuses an empty path and a NUL;
under the Windows rules a path that already starts with `\\?\` or `\\.\` (the primitive adds the extended prefix itself)
or whose extended form is longer than 32,767 code units (`TooLong`); under the Linux and macOS rules text with an
unpaired surrogate. The length on Linux and macOS is left to the kernel, which refuses an over-long path with
`ENAMETOOLONG` instead of cutting it.

##### ToUnicodeStringBytes(name)

Returns twice the number of code units as a `ushort`, computed in 64 bits and refused with `TooLong` above 65,534 bytes,
so a length is never converted by an unchecked cast. It is the only way a Windows primitive builds the length of a
`UNICODE_STRING` or of a rename-information name.

##### TryGetUtf8Length(name, out bytes)

Measures a name as UTF-8 and returns false for an unpaired surrogate.

#### Where the Contract Is Enforced

1. *The policy*, before a decision uses a name (the fault the caller sees): `AccessEvaluator.CheckWritten` for every
   component of a written path in every link mode, and `PathWalker` for every name it looks up, including a name met in
   a link target and a name of a real path.
2. *The primitives*, before every native call (the guarantee, independent of the policy): every name call of
   `WindowsPrimitives`, `PosixPrimitives` (and the `LinuxPrimitives` and `MacPrimitives` overrides), and
   `ManagedPrimitives`. Documented exceptions, each with a comment at the call: the `OpenSelf` of
   `WindowsPrimitives.ReopenDirectory`, the literal `.` of `PosixPrimitives.ReopenDirectory` and `OpenFolderStream`, and
   the `AT_EMPTY_PATH` query of `LinuxPrimitives`, none of which takes a caller-supplied name.
3. *Names that come back*, which become input: the length and offset fields of a Windows listing and reparse buffer are
   bounded, and the names and paths that Linux and macOS return are decoded without substitution (see
   *PosixPrimitives*).

A normalized, case-folded, or otherwise derived key is a policy value and is never sent to the operating system.

#### Error Handling

`Check` reports the fault; `Require`, `RequireFullPath`, and `ToUnicodeStringBytes` throw `PathException` (`InvalidName`
or `TooLong`, no new fault). Only null arguments throw `ArgumentNullException`.

#### Dependencies

- *PathSyntax* - the `PathRules` (Windows or POSIX) that choose the rule set
- *PathErrors* - the `PathFault` codes and `PathException`

#### Callers

- *AccessEvaluator* and *PathWalker* - the policy check of a written, walked, or listed name
- *WindowsPrimitives*, *PosixPrimitives*, *LinuxPrimitives*, *MacPrimitives*, and *ManagedPrimitives* - the check before
  every native call
