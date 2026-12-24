package FileScope_ReferenceSyntax {
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def ReferenceSyntax {
        doc /* The one classifier of reference text as a document wrote it: refuses what is never a local file (remote URL, network path, device path, stream selector, drive-relative path, blank text, control characters) before any file-system access, and tells a relative path from a rooted local path, including a local 'file:' URI. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Resources/ReferenceSyntax.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Resources/ReferenceSyntaxTests.cs");
            designFiles = ("docs/design/file-scope/resources/reference-syntax.md");
            verificationFiles = ("docs/verification/file-scope/resources/reference-syntax.md");
            requirementFiles = ("docs/reqstream/file-scope/resources/reference-syntax.yaml");
        }
    }

    // Refusals are reported as decisions with the shared faults.
    dependency ReferenceSyntax to PathErrors;
}
