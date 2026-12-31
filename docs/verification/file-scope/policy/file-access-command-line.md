### FileAccessCommandLine Unit Verification Design

#### Verification Approach

`FileAccessCommandLine` is verified by the unit tests in
`test/DemaConsulting.FileScope.Tests/Policy/FileAccessCommandLineTests.cs` (prefix `FileAccessCommandLine`). The
parsing, the messages, and the help lines need no file system. The content-scope scenarios run on real temporary trees
(`TestTree`) with real folder links and hard links, because the unit forwards the decisions of `Scope.Create` and the
tests must show what a created scope reads and refuses. No part of the library is substituted, except in the two
scenarios that a real machine cannot provoke: a root on a network share or a file system not known to be local is
simulated with the fault-injecting primitives (`FaultInjectingPrimitives.MapLocality`), and a platform without
race-safe operations with the scripted primitives, both passed to the unit through its internal scope-factory seam
(`CreateContentScopeUsing`). Expected message texts are written out in full in the tests, never read from a checked-in
document.

#### Test Environment

The standard test runner (xUnit v3 on Microsoft.Testing.Platform) on Windows, Linux, and macOS. The link scenarios use a
junction on Windows and a symbolic link elsewhere (`TestTree.FolderLink`), which every CI platform can create; the hard
link scenarios use `TestTree.HardLink`. The network scenarios skip on a platform that has only the name-based managed
primitives, because there are no native primitives to wrap.

#### Acceptance Criteria

The unit passes when every test below passes: every option, value, conflict, and refusal has the exact message of the
contract, a refused value changes nothing, the scopes read what the roots allow and refuse everything else, a default
root that the nesting rules refuse is skipped while every other fault is raised, and no scope the unit creates
accepts reduced guarantees or hard links.

#### Test Scenarios

Each requirement is followed by the tests that verify it.

**FileScope-Policy-FileAccessCommandLine-Options** - the two options and their position in an argument list:

- `FileAccessCommandLine_IsOption_ExactNamesOnly_Recognized` - exactly the two names are options, case-sensitively;
  near misses and an `=` form are not; null throws.
- `FileAccessCommandLine_Consume_ModeAndRoot_ReturnsIndexAfterValue` - the index after the value is returned and the
  options take effect.
- `FileAccessCommandLine_Consume_InvalidIndexOrNotAnOption_Throws` - a null list, an index outside the list, and an
  argument that is not an option throw; an argument that looks like an option is an ordinary value, refused as an
  invalid mode.
- `FileAccessCommandLine_Accept_UnknownOptionOrNullArguments_Throws` - an unknown option and null arguments throw and
  change nothing.

**FileScope-Policy-FileAccessCommandLine-Modes** - the values, the default, and the implication:

- `FileAccessCommandLine_Accept_ModeValues_CaseInsensitiveAndTrimmed` - the three values in any case with white space.
- `FileAccessCommandLine_Accept_ModeGivenTwice_LastWins` - the last value wins.
- `FileAccessCommandLine_Defaults_NoOptions_FollowNotContainedNoRoots` - follow, not contained, no roots.
- `FileAccessCommandLine_Accept_RootsAlone_ImpliesWithinAndKeepsOrderAsWritten` - roots alone imply within and are kept
  as written in order, in a view that shows later roots.
- `FileAccessCommandLine_Accept_RootsThenExplicitMode_ExplicitModeWins` - an explicit mode before or after the roots.

**FileScope-Policy-FileAccessCommandLine-InvalidValue** - any other value:

- `FileAccessCommandLine_Accept_UnknownModeValue_RefusedWithSharedMessage` - an unknown, an empty, a blank, and
  almost-valid values (`roots,roots`, `roots,`, `any,roots`, `within,block`) are refused with the shared message that
  quotes the trimmed value.
- `FileAccessCommandLine_Accept_RefusedValue_LeavesStateUnchanged` - after a refused mode and a refused root the mode,
  the roots, and the names that later messages use are the earlier ones.

**FileScope-Policy-FileAccessCommandLine-LegacyValues** - the values of earlier tools:

- `FileAccessCommandLine_Accept_LegacyValues_RefusedNamingReplacement` - the five legacy values, the other order, any
  case, and trimmed tokens are refused with the replacement named, and the note is added for `no-symlinks` only.
- `FileAccessCommandLine_Accept_LegacyValue_NeverChangesTheMode` - a refused legacy value never changes the mode.

**FileScope-Policy-FileAccessCommandLine-MissingValue** - an option without a value:

- `FileAccessCommandLine_Consume_ModeAtEnd_RefusedNeedsMode` - the message says a mode is needed.
- `FileAccessCommandLine_Consume_RootAtEnd_RefusedNeedsFolderOrFile` - the message says a folder or file is needed and
  nothing was recorded.
- `FileAccessCommandLine_Accept_BlankRoot_RefusedNeedsFolderOrFile` - an empty or blank root is a missing value.
- `FileAccessCommandLine_MissingValue_BuildsTheSameMessage` - the static builder gives the same messages, also for a
  source.

**FileScope-Policy-FileAccessCommandLine-Source** - the name of the source in messages:

- `FileAccessCommandLine_Accept_WithSource_MessagesNameTheSource` - an invalid value, a legacy value, and a blank root
  name the source.
- `FileAccessCommandLine_Accept_BlankSource_Throws` - a blank source throws and changes nothing.

**FileScope-Policy-FileAccessCommandLine-HelpLines** - the two help lines:

- `FileAccessCommandLine_HelpLines_TwoLinesWithNormativeWords` - the words of both lines, the separate columns, and that
  the usage column pads to thirty characters.

**FileScope-Policy-FileAccessCommandLine-FollowConflict** - roots with an explicit follow:

- `FileAccessCommandLine_CreateContentScope_RootsWithExplicitFollow_RefusedInEitherOrder` - the conflict message, in
  either order, from the scope and from the options.
- `FileAccessCommandLine_CreateContentScope_FollowThenWithinWithRoots_Accepted` - a later mode replaces the follow and
  the combination is valid.
- `FileAccessCommandLine_CreateContentScope_ConflictWithSource_NamesTheModeSource` - the message names the source of the
  first root and of the mode.

**FileScope-Policy-FileAccessCommandLine-TrustedFollow** - the follow mode:

- `FileAccessCommandLine_CreateContentScope_Follow_TrustedScopeOnWorkingDirectory` - links are followed, there are no
  roots, the base is the working directory, and the source files are ignored.
- `FileAccessCommandLine_CreateContentScope_RelativeWorkingDirectory_Refused` - `Unsupported` in the follow mode and in
  the contained modes.
- `FileAccessCommandLine_CreateContentOptions_Follow_TrustedOptions` - the options equal the trusted options.

**FileScope-Policy-FileAccessCommandLine-Roots** - explicit roots:

- `FileAccessCommandLine_CreateContentScope_RelativeRoot_ResolvedAgainstWorkingDirectory` - a relative root is resolved
  against the working directory; a path outside is refused.
- `FileAccessCommandLine_CreateContentScope_ModeApplied_WithinFollowsInsideLinkBlockRefuses` - a link inside the root is
  followed at within and refused at block.
- `FileAccessCommandLine_CreateContentScope_FileRoot_ReadsFileAndRefusesWrite` - a file root is read, is read-only, and
  allows nothing else.
- `FileAccessCommandLine_CreateContentScope_MissingRoot_RefusedWithSharedNotFoundMessage` - the exact message of the
  contract for `build/out`.
- `FileAccessCommandLine_CreateContentScope_ExplicitRootsIgnoreSourceFiles` - the folder of a source file is not a root.
- `FileAccessCommandLine_CreateContentScope_ExplicitNestedRootThroughLink_RefusedNamingTheRealPathFix` - explicit roots
  that lie inside one another through a link are refused at both modes with the advice to name the real path, and are
  not skipped.

**FileScope-Policy-FileAccessCommandLine-DefaultRoots** - the default roots:

- `FileAccessCommandLine_CreateContentScope_NoRoots_WorkingDirectoryAndSourceFolders` - the working directory and the
  folders of relative and absolute source files, in order, in both modes.
- `FileAccessCommandLine_CreateContentScope_SourceFolderInsideWorkingDirectory_Succeeds` - a nested default root.
- `FileAccessCommandLine_CreateContentScope_SourceFolderAboveWorkingDirectory_Succeeds` - a default root that contains
  the working directory.
- `FileAccessCommandLine_CreateContentScope_SameSourceFolderTwice_Succeeds` - one root for the same folder.
- `FileAccessCommandLine_CreateContentScope_SourceFolderReachedThroughLink_SkippedNotFailed` - a source folder behind a
  link the mode refuses is skipped in both modes, the folders before and after it are kept, and a file behind the link
  is refused when it is used (`LinkRefused` at block, `OutsideRoots` at within).
- `FileAccessCommandLine_CreateContentScope_UntraceableSourceFolder_SkippedWhileExplicitRootRefused` - a source folder
  whose path cannot be traced (a link whose target cannot be followed by names, with the primitives scripted) is
  skipped in both modes like any other nesting refusal, while the same folder named as an explicit root next to
  another root is refused with `InvalidOption` naming it.
- `FileAccessCommandLine_CreateContentScope_NoSourceFiles_WorkingDirectoryOnly` - the working directory only.
- `FileAccessCommandLine_CreateContentScope_InvalidSourceFile_Throws` - an empty or null entry and null arguments throw.
- `FileAccessCommandLine_CreateContentScope_SourceFolderMissing_RefusedNotFound` - a source folder that does not exist
  is refused with `NotFound` and is not skipped, and the message names the folder and the source file, not a root.
- `FileAccessCommandLine_CreateContentScope_ManySourceFolders_CreatesTheScopeOnce` - many distinct source folders (and
  repeats) ask the scope factory once, so building the default roots is linear in the number of source files.
- `FileAccessCommandLine_CreateContentScope_WorkingDirectoryMissing_NotBlamedOnSourceFile` - a missing working
  directory keeps the catalog message and is not blamed on a source file.
- `FileAccessCommandLine_CreateContentScope_MissingRootOfAnotherSource_BlamesThatSourceOnly` - a missing root is
  blamed on the source file whose folder it is, and a missing root that is no source folder is propagated unchanged.

**FileScope-Policy-FileAccessCommandLine-NoReducedGuarantees** - no opt-in:

- `FileAccessCommandLine_CreateContentScope_RootNotLocal_NetworkRefusedWithCommandLineFix` - the whole message of the
  contract with the command-line fix, and no handle leaked.
- `FileAccessCommandLine_CreateContentScope_DefaultRootNotLocal_NetworkRefusedNotSkipped` - a default root that is not
  local is raised, not skipped.
- `FileAccessCommandLine_CreateContentScope_RootNotLocalWithSource_NamesTheSource` - the fix names the source of the
  mode.
- `FileAccessCommandLine_CreateContentScope_PrimitivesWithoutRaceSafety_RefusedNeverManaged` - `Unsupported` for
  explicit and default roots, and no options asked for reduced guarantees.
- `FileAccessCommandLine_CreateContentScope_HardLinkedFile_RefusedInWithinAndBlock` - a hard-linked file is refused at
  both modes and no options asked for either opt-in.

**FileScope-Policy-FileAccessCommandLine-ScopeOptions** - the options of the run:

- `FileAccessCommandLine_CreateContentOptions_Contained_DescribesTheRunWithoutOptIns` - the options of explicit and of
  default roots, without the opt-ins, create an equal scope.
