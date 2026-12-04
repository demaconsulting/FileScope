package FileScope_PathIdentity {
    private import SoftwareItemMetadata::*;

    part def PathIdentity {
        doc /* The single path comparer: ignoring case on Windows and macOS, exact on Linux. (Planned; documented in the Paths subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/paths.md");
            verificationFiles = ("docs/verification/file-scope/paths.md");
            requirementFiles = ("docs/reqstream/file-scope/paths.yaml");
        }
    }
}
