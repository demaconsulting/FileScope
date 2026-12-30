package FileScope_WritingSubsystem {
    public import FileScope_ParentWalker::*;
    public import FileScope_OutputWriter::*;
    public import FileScope_AtomicWriteStream::*;
    public import FileScope_InPlaceRewriter::*;
    public import FileScope_TreeDeleter::*;
    public import FileScope_ScratchDirectory::*;
    public import FileScope_LinkCreator::*;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def WritingSubsystem {
        doc /* Every operation that changes the file system: atomic outputs (whole and streamed), exclusive creation, folder creation, moves and renames of a file, a folder, or a link as a name, single, empty-folder, conditional, and tree deletion, the cleanup of stale temporary files, scratch folders (with link fixtures for tests), and, planned, in-place rewriting. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.FileScope.Tests/Writing/WritingSubsystemTests.cs");
            designFiles = ("docs/design/file-scope/writing.md");
            verificationFiles = ("docs/verification/file-scope/writing.md");
            requirementFiles = ("docs/reqstream/file-scope/writing.yaml");
        }

        port api : OutputApi;

        part parentWalker : ParentWalker;
        part outputWriter : OutputWriter;
        part atomicWriteStream : AtomicWriteStream;
        part inPlaceRewriter : InPlaceRewriter;
        part treeDeleter : TreeDeleter;
        part scratchDirectory : ScratchDirectory;
        part linkCreator : LinkCreator;
    }
}
