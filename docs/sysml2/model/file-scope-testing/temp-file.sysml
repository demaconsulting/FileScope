package FileScopeTesting_TempFile {
    private import FileScope_ScratchDirectory::ScratchDirectory;
    private import SoftwareItemMetadata::*;

    part def TempFile {
        doc /* A temporary file with a chosen extension that leaves no other file behind. (Planned; documented in the FileScope.Testing system design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope-testing.md");
            verificationFiles = ("docs/verification/file-scope-testing.md");
            requirementFiles = ("docs/reqstream/file-scope-testing.yaml");
        }
    }

    // Core FileScope units this helper is built on.
    dependency TempFile to ScratchDirectory;
}
