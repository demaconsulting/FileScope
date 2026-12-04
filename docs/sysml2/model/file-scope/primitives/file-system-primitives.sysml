package FileScope_FileSystemPrimitives {
    private import SoftwareItemMetadata::*;

    part def FileSystemPrimitives {
        doc /* The internal primitive interface, handle and fact types, platform capabilities, and selection of the platform implementation. (Planned; documented in the Primitives subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/primitives.md");
            verificationFiles = ("docs/verification/file-scope/primitives.md");
            requirementFiles = ("docs/reqstream/file-scope/primitives.yaml");
        }
    }
}
