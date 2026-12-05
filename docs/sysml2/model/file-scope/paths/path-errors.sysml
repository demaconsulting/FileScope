package FileScope_PathErrors {
    private import SoftwareItemMetadata::*;

    part def PathErrors {
        doc /* Fault codes, PathException, PathAccessException, PathDecision, and PathDiagnostic shared by every subsystem. (Planned; documented in the Paths subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/paths.md");
            verificationFiles = ("docs/verification/file-scope/paths.md");
            requirementFiles = ("docs/reqstream/file-scope/paths.yaml");
        }
    }
}
