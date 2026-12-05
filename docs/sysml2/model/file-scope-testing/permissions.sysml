package FileScopeTesting_Permissions {
    private import SoftwareItemMetadata::*;

    part def Permissions {
        doc /* Makes entries read-only or unreadable on every operating system and restores them on disposal. (Planned; documented in the FileScope.Testing system design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope-testing.md");
            verificationFiles = ("docs/verification/file-scope-testing.md");
            requirementFiles = ("docs/reqstream/file-scope-testing.yaml");
        }
    }
}
