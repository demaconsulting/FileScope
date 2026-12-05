package FileScopeTesting_TempWorkspace {
    private import FileScope_FsPath::FsPath;
    private import FileScope_ScratchDirectory::ScratchDirectory;
    private import SoftwareItemMetadata::*;

    part def TempWorkspace {
        doc /* A unique owner-only temporary workspace with relative-path helpers, optional markers, and safe disposal. (Planned; documented in the FileScope.Testing system design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope-testing.md");
            verificationFiles = ("docs/verification/file-scope-testing.md");
            requirementFiles = ("docs/reqstream/file-scope-testing.yaml");
        }
    }

    // Core FileScope units this helper is built on.
    dependency TempWorkspace to FsPath;
    dependency TempWorkspace to ScratchDirectory;
}
