package FileScope_ConfigLocator {
    private import FileScope_FsPath::FsPath;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def ConfigLocator {
        doc /* Finds configuration files with an explicit stop rule and reports the search trail. (Planned; documented in the Paths subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/paths.md");
            verificationFiles = ("docs/verification/file-scope/paths.md");
            requirementFiles = ("docs/reqstream/file-scope/paths.yaml");
        }
    }

    // Lexical helpers and the primitive layer it builds on.
    dependency ConfigLocator to FsPath;
    dependency ConfigLocator to FileSystemPrimitives;
}
