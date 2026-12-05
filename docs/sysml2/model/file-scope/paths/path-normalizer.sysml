package FileScope_PathNormalizer {
    private import FileScope_PathSyntax::PathSyntax;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def PathNormalizer {
        doc /* Normalizes separators and collapses '.' and '..' segments lexically, including in extended-length paths. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Paths/PathNormalizer.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Paths/PathNormalizerTests.cs");
            designFiles = ("docs/design/file-scope/paths/path-normalizer.md");
            verificationFiles = ("docs/verification/file-scope/paths/path-normalizer.md");
            requirementFiles = ("docs/reqstream/file-scope/paths/path-normalizer.yaml");
        }
    }

    // Normalizes parsed paths and refuses unresolvable forms with PathException.
    dependency PathNormalizer to PathSyntax;
    dependency PathNormalizer to PathErrors;
}
