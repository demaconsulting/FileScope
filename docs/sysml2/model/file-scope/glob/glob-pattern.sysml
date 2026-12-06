package FileScope_GlobPattern {
    private import FileScope_PatternSplitter::PatternSplitter;
    private import FileScope_PathSyntax::PathSyntax;
    private import FileScope_PathNormalizer::PathNormalizer;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def GlobPattern {
        doc /* A compiled glob pattern and its options (case, braces, dot entries) matching paths from their text with bounded cost, and answering the pruning and literal-segment queries of a walk. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Glob/GlobPattern.cs", "src/DemaConsulting.FileScope/Glob/GlobOptions.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Glob/GlobPatternTests.cs");
            designFiles = ("docs/design/file-scope/glob/glob-pattern.md");
            verificationFiles = ("docs/verification/file-scope/glob/glob-pattern.md");
            requirementFiles = ("docs/reqstream/file-scope/glob/glob-pattern.yaml");
        }
    }

    // Collaborators used to parse and match patterns.
    dependency GlobPattern to PatternSplitter;
    dependency GlobPattern to PathSyntax;
    dependency GlobPattern to PathNormalizer;
    dependency GlobPattern to PathErrors;
}
