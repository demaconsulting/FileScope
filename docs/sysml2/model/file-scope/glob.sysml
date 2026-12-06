package FileScope_GlobSubsystem {
    public import FileScope_GlobPattern::*;
    public import FileScope_PatternList::*;
    public import FileScope_PatternSplitter::*;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def GlobSubsystem {
        doc /* The pattern language: parsing, matching relative paths, ordered pattern lists, ignore sets, and splitting absolute patterns. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.FileScope.Tests/Glob/GlobSubsystemTests.cs");
            designFiles = ("docs/design/file-scope/glob.md");
            verificationFiles = ("docs/verification/file-scope/glob.md");
            requirementFiles = ("docs/reqstream/file-scope/glob.yaml");
        }

        port api : GlobApi;

        part globPattern : GlobPattern;
        part patternList : PatternList;
        part patternSplitter : PatternSplitter;
    }
}
