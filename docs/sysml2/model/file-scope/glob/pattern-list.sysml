package FileScope_PatternList {
    private import FileScope_GlobPattern::GlobPattern;
    private import SoftwareItemMetadata::*;

    part def PatternList {
        doc /* An ordered include and exclude list with an ignore set; the last matching pattern decides. (Planned; documented in the Glob subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/glob.md");
            verificationFiles = ("docs/verification/file-scope/glob.md");
            requirementFiles = ("docs/reqstream/file-scope/glob.yaml");
        }
    }

    // Collaborators used to parse and match patterns.
    dependency PatternList to GlobPattern;
}
