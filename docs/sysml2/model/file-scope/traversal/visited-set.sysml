package FileScope_VisitedSet {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def VisitedSet {
        doc /* The set of folder identities entered during one walk. (Planned; documented in the Traversal subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/traversal.md");
            verificationFiles = ("docs/verification/file-scope/traversal.md");
            requirementFiles = ("docs/reqstream/file-scope/traversal.yaml");
        }
    }

    // Collaborators used to walk, decide, and report.
    dependency VisitedSet to FileSystemPrimitives;
}
