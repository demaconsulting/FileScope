package FileScope_PathErrors {
    private import SoftwareItemMetadata::*;

    part def PathErrors {
        doc /* Fault codes (the four resolver faults RemoteRefused, TooLarge, TooMany, and Hidden appended in 0.2.1), PathException, PathAccessException, PathDecision, and the one-line message catalog shared by every subsystem; a LinkRefused refusal can name the refused link as the caller wrote it (LinkPath on the decision and the access exception). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Paths/PathErrors.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Paths/PathErrorsTests.cs");
            designFiles = ("docs/design/file-scope/paths/path-errors.md");
            verificationFiles = ("docs/verification/file-scope/paths/path-errors.md");
            requirementFiles = ("docs/reqstream/file-scope/paths/path-errors.yaml");
        }
    }
}
