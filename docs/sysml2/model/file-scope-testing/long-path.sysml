package FileScopeTesting_LongPath {
    private import FileScope_FsPath::FsPath;
    private import SoftwareItemMetadata::*;

    part def LongPath {
        doc /* Builds long-path folder trees and extended-length and local network forms of a path. (Planned; documented in the FileScope.Testing system design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope-testing.md");
            verificationFiles = ("docs/verification/file-scope-testing.md");
            requirementFiles = ("docs/reqstream/file-scope-testing.yaml");
        }
    }

    // Core FileScope units this helper is built on.
    dependency LongPath to FsPath;
}
