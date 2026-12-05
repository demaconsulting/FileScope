package FileScope_PathSyntax {
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def PathSyntax {
        doc /* Classifies a path (relative, fully qualified, extended-length, network, device, drive- or root-relative) and splits it into root and segments. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Paths/PathSyntax.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Paths/PathSyntaxTests.cs");
            designFiles = ("docs/design/file-scope/paths/path-syntax.md");
            verificationFiles = ("docs/verification/file-scope/paths/path-syntax.md");
            requirementFiles = ("docs/reqstream/file-scope/paths/path-syntax.yaml");
        }
    }

    // Refuses empty, NUL, and share-less network text with PathException.
    dependency PathSyntax to PathErrors;
}
