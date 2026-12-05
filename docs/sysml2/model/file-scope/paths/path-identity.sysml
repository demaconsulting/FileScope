package FileScope_PathIdentity {
    private import SoftwareItemMetadata::*;

    part def PathIdentity {
        doc /* The single path comparer: exact on Linux, ignoring case on Windows, and ignoring case after Unicode normalization form C on macOS. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Paths/PathIdentity.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Paths/PathIdentityTests.cs");
            designFiles = ("docs/design/file-scope/paths/path-identity.md");
            verificationFiles = ("docs/verification/file-scope/paths/path-identity.md");
            requirementFiles = ("docs/reqstream/file-scope/paths/path-identity.yaml");
        }
    }
}
