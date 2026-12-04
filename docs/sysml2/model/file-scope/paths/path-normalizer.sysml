package FileScope_PathNormalizer {
    private import FileScope_PathSyntax::PathSyntax;
    private import SoftwareItemMetadata::*;

    part def PathNormalizer {
        doc /* Normalizes separators and collapses '.' and '..' segments lexically, including in extended-length paths. (Planned; documented in the Paths subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/paths.md");
            verificationFiles = ("docs/verification/file-scope/paths.md");
            requirementFiles = ("docs/reqstream/file-scope/paths.yaml");
        }
    }

    // Lexical helpers and the primitive layer it builds on.
    dependency PathNormalizer to PathSyntax;
}
