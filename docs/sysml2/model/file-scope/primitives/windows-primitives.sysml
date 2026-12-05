package FileScope_WindowsPrimitives {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def WindowsPrimitives {
        doc /* Windows implementation using NtCreateFile relative opens, final-path and file-information queries. (Planned; documented in the Primitives subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/primitives.md");
            verificationFiles = ("docs/verification/file-scope/primitives.md");
            requirementFiles = ("docs/reqstream/file-scope/primitives.yaml");
        }

        port provided : PrimitivesApi;
    }

    // The interface this implementation provides.
    dependency WindowsPrimitives to FileSystemPrimitives;
}
