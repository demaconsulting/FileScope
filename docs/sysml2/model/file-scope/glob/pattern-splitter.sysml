package FileScope_PatternSplitter {
    private import FileScope_PathSyntax::PathSyntax;
    private import FileScope_PathNormalizer::PathNormalizer;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def PatternSplitter {
        doc /* Splits a pattern into its literal base and wildcard tail, folding leading '..' segments. (Planned; documented in the Glob subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/glob.md");
            verificationFiles = ("docs/verification/file-scope/glob.md");
            requirementFiles = ("docs/reqstream/file-scope/glob.yaml");
        }
    }

    // Collaborators used to parse and match patterns.
    dependency PatternSplitter to PathSyntax;
    dependency PatternSplitter to PathNormalizer;
    dependency PatternSplitter to PathErrors;
}
