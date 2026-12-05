package FileScope_ParentWalker {
    private import FileScope_AccessEvaluator::AccessEvaluator;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_PathWalker::PathWalker;
    private import SoftwareItemMetadata::*;

    part def ParentWalker {
        doc /* Reaches and creates the parent folder of a target from a root by a no-follow, handle-relative walk. (Planned; documented in the Writing subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/writing.md");
            verificationFiles = ("docs/verification/file-scope/writing.md");
            requirementFiles = ("docs/reqstream/file-scope/writing.yaml");
        }
    }

    // Collaborators used to reach folders safely and change them.
    dependency ParentWalker to AccessEvaluator;
    dependency ParentWalker to FileSystemPrimitives;
    dependency ParentWalker to PathErrors;
    dependency ParentWalker to PathWalker;
}
