package FileScope_PathSyntax {
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def PathSyntax {
        doc /* Classifies a path (relative, fully qualified, extended-length, network, device, drive- or root-relative) and splits it into root and segments; returns the caller's text through a surviving segment, so a refusal names a component as written. */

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
