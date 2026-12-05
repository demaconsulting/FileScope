package FileScope_GlobPattern {
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def GlobPattern {
        doc /* A compiled glob pattern and its options (case, braces, dot entries) matching relative paths. (Planned; documented in the Glob subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/glob.md");
            verificationFiles = ("docs/verification/file-scope/glob.md");
            requirementFiles = ("docs/reqstream/file-scope/glob.yaml");
        }
    }

    // Collaborators used to parse and match patterns.
    dependency GlobPattern to PathErrors;
}
