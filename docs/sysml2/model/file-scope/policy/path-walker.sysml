package FileScope_PathWalker {
    private import FileScope_AccessEvaluator::AccessEvaluator;
    private import FileScope_RootSet::RootSet;
    private import FileScope_ScopeOptions::ScopeOptions;
    private import FileScope_PathSyntax::PathSyntax;
    private import FileScope_PathNormalizer::PathNormalizer;
    private import FileScope_FsPath::FsPath;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def PathWalker {
        doc /* The shared handle-based resolution walk that applies the link mode on every operating system, using kernel fast paths only to refuse or defer, and keeping every opened entry on the mount of the folder it was opened from unless it is a held root; refuses every link met on the walk at the block level, except that a link whose own name the deny patterns refuse is refused with Denied first, asked at the one place where the walk refuses a link (decision C14, rule G7); names a refused link by the caller's text through it, walking again when the kernel fast path refused without saying which link, and, when a link leads outside the roots, naming the link in the message of the refusal (never its target); walks a file root as a folder root that contains only that file and never lists or opens another name in its folder; resolves, for a write, the folder and final name of a name that is a link (resolve-to-parent mode, decision C13) from held handles under the link mode, as a change decision, for a target that must be under a root of the same scope (decision C14, rule G4); lands an absolute link target under a root by the file-system identity of the folders its path stands in (walked by names from its file-system root with the nested-root walk, continued from the held handle of the root it first stands in), never by comparing the text of the target with the text of a root; exposes whether a root starts with reduced guarantees so that a caller that cannot report a reduction can refuse it as a gate. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Policy/PathWalker.cs");
            testFiles = (
                "test/DemaConsulting.FileScope.Tests/Policy/PathWalkerTests.cs",
                "test/DemaConsulting.FileScope.Tests/Policy/PathWalkerRaceTests.cs");
            designFiles = ("docs/design/file-scope/policy/path-walker.md");
            verificationFiles = ("docs/verification/file-scope/policy/path-walker.md");
            requirementFiles = ("docs/reqstream/file-scope/policy/path-walker.yaml");
        }
    }

    // Collaborators that the walk asks for decisions, root handles, parsing, faults, and policy-free primitives.
    dependency PathWalker to AccessEvaluator;
    dependency PathWalker to RootSet;
    dependency PathWalker to ScopeOptions;
    dependency PathWalker to PathSyntax;
    dependency PathWalker to PathNormalizer;
    dependency PathWalker to FsPath;
    dependency PathWalker to PathErrors;
    dependency PathWalker to FileSystemPrimitives;

    // Checks every name it looks up against the native name contract.
    dependency PathWalker to FileScope_NativeComponent::NativeComponent;
}
