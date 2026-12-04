package FileScopeTesting_CliRunner {
    private import SoftwareItemMetadata::*;

    part def CliRunner {
        doc /* Runs a program out of process with explicit working directory, environment, and timeout. (Planned; documented in the FileScope.Testing system design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope-testing.md");
            verificationFiles = ("docs/verification/file-scope-testing.md");
            requirementFiles = ("docs/reqstream/file-scope-testing.yaml");
        }
    }
}
