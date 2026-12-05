package FileScope_TreeDeleter {
    private import FileScope_ParentWalker::ParentWalker;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def TreeDeleter {
        doc /* Deletes a folder tree depth-first, removing links as links. (Planned; documented in the Writing subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/writing.md");
            verificationFiles = ("docs/verification/file-scope/writing.md");
            requirementFiles = ("docs/reqstream/file-scope/writing.yaml");
        }
    }

    // Collaborators used to reach folders safely and change them.
    dependency TreeDeleter to ParentWalker;
    dependency TreeDeleter to FileSystemPrimitives;
}
