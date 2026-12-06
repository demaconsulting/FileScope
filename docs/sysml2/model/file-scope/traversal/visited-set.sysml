package FileScope_VisitedSet {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def VisitedSet {
        doc /* The set of folder identities entered during one glob, so cycles and aliases are entered once. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Traversal/VisitedSet.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Traversal/VisitedSetTests.cs");
            designFiles = ("docs/design/file-scope/traversal/visited-set.md");
            verificationFiles = ("docs/verification/file-scope/traversal/visited-set.md");
            requirementFiles = ("docs/reqstream/file-scope/traversal/visited-set.yaml");
        }
    }

    // Collaborators used to walk, decide, and report.
    dependency VisitedSet to FileSystemPrimitives;
}
