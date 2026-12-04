package FileScopeTesting_Fixtures {
    private import FileScope_FsPath::FsPath;
    private import FileScope_ConfigLocator::ConfigLocator;
    private import SoftwareItemMetadata::*;

    part def Fixtures {
        doc /* Locates test data under the test output folder and the repository root by marker. (Planned; documented in the FileScope.Testing system design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope-testing.md");
            verificationFiles = ("docs/verification/file-scope-testing.md");
            requirementFiles = ("docs/reqstream/file-scope-testing.yaml");
        }
    }

    // Core FileScope units this helper is built on.
    dependency Fixtures to FsPath;
    dependency Fixtures to ConfigLocator;
}
