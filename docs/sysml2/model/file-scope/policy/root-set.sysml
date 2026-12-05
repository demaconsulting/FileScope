package FileScope_RootSet {
    private import FileScope_FsPath::FsPath;
    private import FileScope_PathIdentity::PathIdentity;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def RootSet {
        doc /* Roots captured as real paths and held open for the lifetime of a scope. (Planned; documented in the Policy subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/policy.md");
            verificationFiles = ("docs/verification/file-scope/policy.md");
            requirementFiles = ("docs/reqstream/file-scope/policy.yaml");
        }
    }

    // Collaborators that the decision or entry point delegates to.
    dependency RootSet to FsPath;
    dependency RootSet to PathIdentity;
    dependency RootSet to FileSystemPrimitives;
}
