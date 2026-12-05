package FileScopeTesting_TestPaths {
    private import FileScope_FsPath::FsPath;
    private import SoftwareItemMetadata::*;

    part def TestPaths {
        doc /* The test-code path join with the core library's semantics. (Planned; documented in the FileScope.Testing system design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope-testing.md");
            verificationFiles = ("docs/verification/file-scope-testing.md");
            requirementFiles = ("docs/reqstream/file-scope-testing.yaml");
        }
    }

    // Core FileScope units this helper is built on.
    dependency TestPaths to FsPath;
}
