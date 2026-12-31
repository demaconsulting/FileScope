package FileScope_GlobEnumerator {
    private import FileScope_PatternList::PatternList;
    private import FileScope_PatternSplitter::PatternSplitter;
    private import FileScope_TreeWalker::TreeWalker;
    private import FileScope_VisitedSet::VisitedSet;
    private import FileScope_PathWalker::PathWalker;
    private import FileScope_PathIdentity::PathIdentity;
    private import FileScope_FsPath::FsPath;
    private import SoftwareItemMetadata::*;

    part def GlobEnumerator {
        doc /* Evaluates a pattern list against the file system through a scope and returns sorted, deduplicated matches with counts, missing literals, diagnostics (a denied file or literal is reported as a Refused diagnostic, never matched and never missing, decision C17), and the reduced-guarantee report. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Traversal/GlobEnumerator.cs", "src/DemaConsulting.FileScope/Traversal/GlobResult.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Traversal/GlobEnumeratorTests.cs");
            designFiles = ("docs/design/file-scope/traversal/glob-enumerator.md");
            verificationFiles = ("docs/verification/file-scope/traversal/glob-enumerator.md");
            requirementFiles = ("docs/reqstream/file-scope/traversal/glob-enumerator.yaml");
        }
    }

    // Collaborators used to walk, decide, and report.
    dependency GlobEnumerator to PatternList;
    dependency GlobEnumerator to PatternSplitter;
    dependency GlobEnumerator to TreeWalker;
    dependency GlobEnumerator to VisitedSet;
    dependency GlobEnumerator to PathWalker;
    dependency GlobEnumerator to PathIdentity;
    dependency GlobEnumerator to FsPath;
}
