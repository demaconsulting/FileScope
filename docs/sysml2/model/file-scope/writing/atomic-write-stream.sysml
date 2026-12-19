package FileScope_AtomicWriteStream {
    private import FileScope_OutputWriter::OutputWriter;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def AtomicWriteStream {
        doc /* A write-only stream over a temporary file next to an output's destination: a commit flushes it (unless the scope's durability is relaxed), replaces the destination in one step, and flushes the folder, and disposal without a commit discards it, so the previous content is never lost. No in-place truncating stream exists (decision C10). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Writing/AtomicWriteStream.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Writing/AtomicWriteStreamTests.cs");
            designFiles = ("docs/design/file-scope/writing/atomic-write-stream.md");
            verificationFiles = ("docs/verification/file-scope/writing/atomic-write-stream.md");
            requirementFiles = ("docs/reqstream/file-scope/writing/atomic-write-stream.yaml");
        }
    }

    // The unit that publishes the temporary file as the destination or discards it.
    dependency AtomicWriteStream to OutputWriter;

    // The owned folder and temporary file handles.
    dependency AtomicWriteStream to FileSystemPrimitives;

    // Faults and decisions of a refused commit.
    dependency AtomicWriteStream to PathErrors;
}
