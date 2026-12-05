package FileScope_ScratchDirectory {
    private import FileScope_TreeDeleter::TreeDeleter;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def ScratchDirectory {
        doc /* A unique owner-only folder under the system temporary folder, deleted as a tree on disposal. (Planned; documented in the Writing subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/writing.md");
            verificationFiles = ("docs/verification/file-scope/writing.md");
            requirementFiles = ("docs/reqstream/file-scope/writing.yaml");
        }
    }

    // Collaborators used to reach folders safely and change them.
    dependency ScratchDirectory to TreeDeleter;
    dependency ScratchDirectory to FileSystemPrimitives;
}
