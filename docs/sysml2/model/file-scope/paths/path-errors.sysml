package FileScope_PathErrors {
    private import SoftwareItemMetadata::*;

    part def PathErrors {
        doc /* Fault codes, PathException, PathAccessException, PathDecision, and the one-line message catalog shared by every subsystem. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Paths/PathErrors.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Paths/PathErrorsTests.cs");
            designFiles = ("docs/design/file-scope/paths/path-errors.md");
            verificationFiles = ("docs/verification/file-scope/paths/path-errors.md");
            requirementFiles = ("docs/reqstream/file-scope/paths/path-errors.yaml");
        }
    }
}
