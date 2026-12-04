package FileScopeTesting_LinkFactory {
    private import SoftwareItemMetadata::*;

    part def LinkFactory {
        doc /* Creates junctions without administrator rights, symbolic links, hard links, and cycles, with capability checks. (Planned; documented in the FileScope.Testing system design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope-testing.md");
            verificationFiles = ("docs/verification/file-scope-testing.md");
            requirementFiles = ("docs/reqstream/file-scope-testing.yaml");
        }
    }
}
