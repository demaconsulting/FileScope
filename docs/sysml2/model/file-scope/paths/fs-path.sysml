package FileScope_FsPath {
    private import FileScope_PathSyntax::PathSyntax;
    private import FileScope_PathNormalizer::PathNormalizer;
    private import FileScope_PathIdentity::PathIdentity;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def FsPath {
        doc /* Public path operations: Join, Normalize, Classify, Resolve, IsUnder, ResolveUnder, and GetOnDiskCase. (Planned; documented in the Paths subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/paths.md");
            verificationFiles = ("docs/verification/file-scope/paths.md");
            requirementFiles = ("docs/reqstream/file-scope/paths.yaml");
        }
    }

    // Lexical helpers and the primitive layer it builds on.
    dependency FsPath to PathSyntax;
    dependency FsPath to PathNormalizer;
    dependency FsPath to PathIdentity;
    dependency FsPath to PathErrors;
    dependency FsPath to FileSystemPrimitives;
}
