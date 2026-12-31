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
        doc /* Roots (folders, or single regular files that behave as a folder root containing only that file, granted by the identity of the file, which is captured when the root is opened and whose handle is kept open on Linux and macOS so the inode cannot be reused; a file root is local only when both the file and its folder are, and a file written with a short 8.3 name is refused) captured as real paths and held open for the lifetime of a scope, in the order given; a scope with more than one root places each root first, with a walk that follows no link (the identities of the folders it stands in are read from handles, and a link blocks the walk in front of it without being read, except the link of a root that is the host's own path, which is read and walked by names when no root can be placed without it, never when its target is a network, device, or volume target; a root whose own path cannot be walked by names at all, such as a link on or above it to such a target, an empty or looping link, or a folder the process cannot search, refuses the scope with InvalidOption naming that root before any root is opened, unless the scope has a single root, which is opened as written), opens by their paths only the outermost roots, as the host wrote them (a root that is itself a link is followed, naming a root authorizes opening it as written) and requires that the open reaches what the placement found (Changed otherwise), and reaches a root inside another root from the held handle of that root by a contained walk under the link mode by the policy walker, never by its path, so that no link below an outer root is opened or followed before the policy decides it and any refusal fails the creation (decision C13); which root is inside which is decided by the file-system identity of the folders the path of each root passes (walked name by name from the file-system root, a folder that denies reading but allows searching passed with a search-only open where the platform has one), never by comparing the text of two roots; decides by the same walk and by identity which root an absolute link target lands under (the walker continues from that root's held handle); tells, live and by identity never by path text, whether a folder is a root or holds one (the folders each root's held handle stands in now, from the real path read from the handle and walked by names, an unknown place failing closed as held), whether a folder is inside another, and whether an entry is the file of a file root, for the moves of a folder (decision C15); looks up, by text, only the root a caller's written path starts from and the root of a reported real path, and the name of a file root that selects what is looked at, which can only refuse or choose among the roots; fails closed on primitives without race-safe reads and on roots not on a known local file system. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Policy/RootSet.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Policy/RootSetTests.cs");
            designFiles = ("docs/design/file-scope/policy/root-set.md");
            verificationFiles = ("docs/verification/file-scope/policy/root-set.md");
            requirementFiles = ("docs/reqstream/file-scope/policy/root-set.yaml");
        }
    }

    // Collaborators that opening the roots and finding a path's root delegate to; the path of each root is walked by names
    // through the primitives, and a nested root is reached by a walker over the roots opened so far (never by its path), so the root set and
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
