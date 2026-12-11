package FileScope_OutputWriter {
    private import FileScope_ParentWalker::ParentWalker;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def OutputWriter {
        doc /* Writes outputs by temporary file and one-step replace (whole, streamed through an AtomicWriteStream that it opens, publishes, and discards, or as a write-only replace-at-open stream that renames the new file over the destination when it is opened), creates new files exclusively, and deletes single entries, all relative to the verified folder handle. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Writing/OutputWriter.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Writing/OutputWriterTests.cs");
            designFiles = ("docs/design/file-scope/writing/output-writer.md");
            verificationFiles = ("docs/verification/file-scope/writing/output-writer.md");
            requirementFiles = ("docs/reqstream/file-scope/writing/output-writer.yaml");
        }
    }

    // Collaborators used to reach folders safely and change them.
    dependency OutputWriter to ParentWalker;
    dependency OutputWriter to FileSystemPrimitives;
    dependency OutputWriter to PathErrors;
}