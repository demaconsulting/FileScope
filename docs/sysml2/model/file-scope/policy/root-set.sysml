package FileScope_RootSet {
    private import FileScope_ScopeOptions::ScopeOptions;
    private import FileScope_PathSyntax::PathSyntax;
    private import FileScope_PathNormalizer::PathNormalizer;
    private import FileScope_FsPath::FsPath;
    private import FileScope_PathIdentity::PathIdentity;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_ManagedPrimitives::ManagedPrimitives;
    private import FileScope_PathWalker::PathWalker;
    private import FileScope_AccessEvaluator::AccessEvaluator;
    private import SoftwareItemMetadata::*;

    part def RootSet {
        doc /* Roots (folders, or single regular files that behave as a folder root containing only that file, granted by the identity of the file, which is captured when the root is opened and whose handle is kept open on Linux and macOS so the inode cannot be reused; a file root is local only when both the file and its folder are, and a file written with a short 8.3 name is refused) captured as real paths and held open for the lifetime of a scope, in the order given; a root inside another root is opened through that root under the link mode by the policy walker, never by its path, and any refusal fails the creation; which root is inside which is decided by the file-system identity of the folders the path of each root passes (walked name by name from the file-system root, a folder that denies reading but allows searching passed with a search-only open where the platform has one), never by comparing the text of two roots; decides by the same walk and by identity which root an absolute link target lands under (the walker continues from that root's held handle); tells, live and by identity never by path text, whether a folder is a root or holds one (the folders each root's held handle stands in now, from the real path read from the handle and walked by names, an unknown place failing closed as held), whether a folder is inside another, and whether an entry is the file of a file root, for the moves of a folder (decision C15); looks up, by text, only the root a caller's written path starts from and the root of a reported real path, and the name of a file root that selects what is looked at, which can only refuse or choose among the roots; fails closed on primitives without race-safe reads and on roots not on a known local file system. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Policy/RootSet.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Policy/RootSetTests.cs");
            designFiles = ("docs/design/file-scope/policy/root-set.md");
            verificationFiles = ("docs/verification/file-scope/policy/root-set.md");
            requirementFiles = ("docs/reqstream/file-scope/policy/root-set.yaml");
        }
    }

    // Collaborators that opening the roots and finding a path's root delegate to; the path of each root is walked by names
    // through the primitives, and a nested root is opened by a walker over the roots opened so far, so the root set and
    // the walker depend on each other.
    dependency RootSet to ScopeOptions;
    dependency RootSet to PathSyntax;
    dependency RootSet to PathNormalizer;
    dependency RootSet to FsPath;
    dependency RootSet to PathIdentity;
    dependency RootSet to PathErrors;
    dependency RootSet to FileSystemPrimitives;
    dependency RootSet to ManagedPrimitives;
    dependency RootSet to PathWalker;
    dependency RootSet to AccessEvaluator;
}
