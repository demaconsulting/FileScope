package FileScope_PortableName {
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def PortableName {
        doc /* Validates generated name segments against one portable rule and maps text to portable names. (Planned; documented in the Paths subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/paths.md");
            verificationFiles = ("docs/verification/file-scope/paths.md");
            requirementFiles = ("docs/reqstream/file-scope/paths.yaml");
        }
    }

    // Lexical helpers and the primitive layer it builds on.
    dependency PortableName to PathErrors;
}
