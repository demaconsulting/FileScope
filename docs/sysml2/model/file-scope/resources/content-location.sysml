package FileScope_ContentLocation {
    private import FileScope_ReferenceSyntax::ReferenceSyntax;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def ContentLocation {
        doc /* The logical location of content: a normalized, forward-slash, ordinal (case-sensitive) path relative to the root of one resolver's namespace, the referrer of a reference; parses a relative path and resolves a reference against the folder of a referring location. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Resources/ContentLocation.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Resources/ContentLocationTests.cs");
            designFiles = ("docs/design/file-scope/resources/content-location.md");
            verificationFiles = ("docs/verification/file-scope/resources/content-location.md");
            requirementFiles = ("docs/reqstream/file-scope/resources/content-location.yaml");
        }
    }

    // Collaborators: the classifier decides what a reference is, and the shared faults report refusals.
    dependency ContentLocation to ReferenceSyntax;
    dependency ContentLocation to PathErrors;
}
