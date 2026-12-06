package FileScope_PatternSplitter {
    private import FileScope_PathSyntax::PathSyntax;
    private import FileScope_PathNormalizer::PathNormalizer;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def PatternSplitter {
        doc /* Splits a pattern into its literal base and wildcard tail, classifying its prefix as a path, folding leading '..' segments, and expanding braces. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Glob/PatternSplitter.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Glob/PatternSplitterTests.cs");
            designFiles = ("docs/design/file-scope/glob/pattern-splitter.md");
            verificationFiles = ("docs/verification/file-scope/glob/pattern-splitter.md");
            requirementFiles = ("docs/reqstream/file-scope/glob/pattern-splitter.yaml");
        }
    }

    // Collaborators used to parse and match patterns.
    dependency PatternSplitter to PathSyntax;
    dependency PatternSplitter to PathNormalizer;
    dependency PatternSplitter to PathErrors;
}
