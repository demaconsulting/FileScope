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
        doc /* The shared handle-based resolution walk that applies the link mode on every operating system, using kernel fast paths only to refuse or defer, and keeping every opened entry on the mount of the folder it was opened from unless it is a held root; names a refused link by the caller's text through it, walking again when the kernel fast path refused without saying which link; opens the entry of a file root by name from its held parent without following a link and never lists or walks from the parent. */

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
}
