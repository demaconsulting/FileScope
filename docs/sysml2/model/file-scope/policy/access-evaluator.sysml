package FileScope_AccessEvaluator {
    private import FileScope_RootSet::RootSet;
    private import FileScope_ScopeOptions::ScopeOptions;
    private import FileScope_PatternList::PatternList;
    private import FileScope_FsPath::FsPath;
    private import FileScope_PathSyntax::PathSyntax;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def AccessEvaluator {
        doc /* Decides whether a written path and an opened entry are allowed under the scope's link mode, roots, and access rules. (Planned; documented in the Policy subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/policy.md");
            verificationFiles = ("docs/verification/file-scope/policy.md");
            requirementFiles = ("docs/reqstream/file-scope/policy.yaml");
        }
    }

    // Collaborators that the decision or entry point delegates to.
    dependency AccessEvaluator to RootSet;
    dependency AccessEvaluator to ScopeOptions;
    dependency AccessEvaluator to PatternList;
    dependency AccessEvaluator to FsPath;
    dependency AccessEvaluator to PathSyntax;
    dependency AccessEvaluator to PathErrors;
    dependency AccessEvaluator to FileSystemPrimitives;
}
