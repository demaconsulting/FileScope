package FileScope_PathSyntax {
    private import SoftwareItemMetadata::*;

    part def PathSyntax {
        doc /* Classifies a path (relative, fully qualified, extended-length, network, device, drive- or root-relative) and splits it into root and segments. (Planned; documented in the Paths subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/paths.md");
            verificationFiles = ("docs/verification/file-scope/paths.md");
            requirementFiles = ("docs/reqstream/file-scope/paths.yaml");
        }
    }
}
