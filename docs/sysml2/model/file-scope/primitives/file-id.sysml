package FileScope_FileId {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_FsPath::FsPath;
    private import SoftwareItemMetadata::*;

    part def FileId {
        doc /* The public identity of a file-system entry (volume and file index, or device and inode), read from an open handle, equal for every hard link of a file; decides whether two paths name the same file. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Primitives/FileId.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Primitives/FileIdTests.cs");
            designFiles = ("docs/design/file-scope/primitives/file-id.md");
            verificationFiles = ("docs/verification/file-scope/primitives/file-id.md");
            requirementFiles = ("docs/reqstream/file-scope/primitives/file-id.yaml");
        }
    }

    // Reads the identity of an open handle through the platform primitives.
    dependency FileId to FileSystemPrimitives;

    // Classifies and normalizes the fully qualified path.
    dependency FileId to FsPath;
}
