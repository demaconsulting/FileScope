package FileScope_InPlaceRewriter {
    private import FileScope_ParentWalker::ParentWalker;
    private import FileScope_AccessEvaluator::AccessEvaluator;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def InPlaceRewriter {
        doc /* Rewrites the file a link resolves to when its content is unchanged, keeping its permissions. (Planned; documented in the Writing subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/writing.md");
            verificationFiles = ("docs/verification/file-scope/writing.md");
            requirementFiles = ("docs/reqstream/file-scope/writing.yaml");
        }
    }

    // Collaborators used to reach folders safely and change them.
    dependency InPlaceRewriter to ParentWalker;
    dependency InPlaceRewriter to AccessEvaluator;
    dependency InPlaceRewriter to FileSystemPrimitives;
    dependency InPlaceRewriter to PathErrors;
}
