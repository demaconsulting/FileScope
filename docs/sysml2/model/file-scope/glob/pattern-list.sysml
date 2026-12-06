package FileScope_PatternList {
    private import FileScope_GlobPattern::GlobPattern;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def PatternList {
        doc /* An ordered include and exclude list with an ignore set; the last matching pattern decides; also decides which folders a walk lists. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Glob/PatternList.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Glob/PatternListTests.cs");
            designFiles = ("docs/design/file-scope/glob/pattern-list.md");
            verificationFiles = ("docs/verification/file-scope/glob/pattern-list.md");
            requirementFiles = ("docs/reqstream/file-scope/glob/pattern-list.yaml");
        }
    }

    // Collaborators used to parse and match patterns.
    dependency PatternList to GlobPattern;
    dependency PatternList to PathErrors;
}
