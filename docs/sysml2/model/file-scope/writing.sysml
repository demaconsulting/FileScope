package FileScope_WritingSubsystem {
    public import FileScope_ParentWalker::*;
    public import FileScope_OutputWriter::*;
    public import FileScope_InPlaceRewriter::*;
    public import FileScope_TreeDeleter::*;
    public import FileScope_ScratchDirectory::*;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def WritingSubsystem {
        doc /* Every operation that changes the file system: atomic outputs, exclusive creation, in-place rewriting, tree deletion, and scratch folders. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.FileScope.Tests/Writing/WritingSubsystemTests.cs");
            designFiles = ("docs/design/file-scope/writing.md");
            verificationFiles = ("docs/verification/file-scope/writing.md");
            requirementFiles = ("docs/reqstream/file-scope/writing.yaml");
        }

        port api : OutputApi;

        part parentWalker : ParentWalker;
        part outputWriter : OutputWriter;
        part inPlaceRewriter : InPlaceRewriter;
        part treeDeleter : TreeDeleter;
        part scratchDirectory : ScratchDirectory;
    }
}
