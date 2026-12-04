package FileScope_OutputWriter {
    private import FileScope_ParentWalker::ParentWalker;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def OutputWriter {
        doc /* Writes outputs by temporary file and one-step replace, and creates new files exclusively. (Planned; documented in the Writing subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/writing.md");
            verificationFiles = ("docs/verification/file-scope/writing.md");
            requirementFiles = ("docs/reqstream/file-scope/writing.yaml");
        }
    }

    // Collaborators used to reach folders safely and change them.
    dependency OutputWriter to ParentWalker;
    dependency OutputWriter to FileSystemPrimitives;
}
