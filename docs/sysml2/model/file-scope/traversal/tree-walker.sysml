package FileScope_TreeWalker {
    private import FileScope_VisitedSet::VisitedSet;
    private import FileScope_PatternList::PatternList;
    private import FileScope_RootSet::RootSet;
    private import FileScope_AccessEvaluator::AccessEvaluator;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_PathWalker::PathWalker;
    private import SoftwareItemMetadata::*;

    part def TreeWalker {
        doc /* Walks a folder tree from held handles, opening each listed name relative to its folder without following, pruning, applying the link mode, deciding on every opened entry, not listing below or matching an entry that the deny patterns refuse, and reporting what it could not do, a denied entry included, as a Refused diagnostic (decision C17). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Traversal/TreeWalker.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Traversal/TreeWalkerTests.cs", "test/DemaConsulting.FileScope.Tests/Traversal/TreeWalkerRaceTests.cs");
            designFiles = ("docs/design/file-scope/traversal/tree-walker.md");
            verificationFiles = ("docs/verification/file-scope/traversal/tree-walker.md");
            requirementFiles = ("docs/reqstream/file-scope/traversal/tree-walker.yaml");
        }
    }

    // Collaborators used to walk, decide, and report.
    dependency TreeWalker to VisitedSet;
    dependency TreeWalker to PatternList;
    dependency TreeWalker to RootSet;
    dependency TreeWalker to AccessEvaluator;
    dependency TreeWalker to FileSystemPrimitives;
    dependency TreeWalker to PathErrors;
    dependency TreeWalker to PathWalker;
}
