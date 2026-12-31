package FileScope_TreeDeleter {
    private import FileScope_ParentWalker::ParentWalker;
    private import FileScope_AccessEvaluator::AccessEvaluator;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def TreeDeleter {
        doc /* Deletes a file, a link, or a folder tree depth-first relative to open folder handles, removing links as links, never entering one or a folder on another mounted file system, and retrying sharing violations on Windows; before anything is removed it decides the top name as a deletion decides it, from its metadata without following it (a link refused at Block, a hard-linked file refused unless hard links are allowed, decision C14, rules G1, G2 and G7; a hard-linked file inside the tree is removed as a name, never decided), then refuses, by identity, a root, a folder that holds a root, and the file of a file root (decision C16), and then scans the subtree for entries that the deny patterns match and refuses the whole deletion before anything is removed, matching each entry again as it is removed so that a denied entry that appeared after the scan is never removed (decision C17), and, in the block mode, which never touches a link, scans the tree without following a link and refuses a path that is itself a link, and a tree that holds a link at any depth, with LinkRefused before anything is removed, after the deny scan (decision C18). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Writing/TreeDeleter.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Writing/TreeDeleterTests.cs");
            designFiles = ("docs/design/file-scope/writing/tree-deleter.md");
            verificationFiles = ("docs/verification/file-scope/writing/tree-deleter.md");
            requirementFiles = ("docs/reqstream/file-scope/writing/tree-deleter.yaml");
        }
    }

    // Collaborators used to reach folders safely and change them.
    dependency TreeDeleter to ParentWalker;
    dependency TreeDeleter to AccessEvaluator;
    dependency TreeDeleter to FileSystemPrimitives;
    dependency TreeDeleter to PathErrors;
}
