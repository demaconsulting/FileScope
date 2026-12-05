package FileScope_TreeWalker {
    private import FileScope_VisitedSet::VisitedSet;
    private import FileScope_AccessEvaluator::AccessEvaluator;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_PathWalker::PathWalker;
    private import SoftwareItemMetadata::*;

    part def TreeWalker {
        doc /* Walks a folder tree from an open handle, pruning, applying the link mode, and reporting unreadable entries. (Planned; documented in the Traversal subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/traversal.md");
            verificationFiles = ("docs/verification/file-scope/traversal.md");
            requirementFiles = ("docs/reqstream/file-scope/traversal.yaml");
        }
    }

    // Collaborators used to walk, decide, and report.
    dependency TreeWalker to VisitedSet;
    dependency TreeWalker to AccessEvaluator;
    dependency TreeWalker to FileSystemPrimitives;
    dependency TreeWalker to PathErrors;
    dependency TreeWalker to PathWalker;
}
