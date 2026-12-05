package FileScope_Scope {
    private import FileScope_ScopeOptions::ScopeOptions;
    private import FileScope_RootSet::RootSet;
    private import FileScope_AccessEvaluator::AccessEvaluator;
    private import FileScope_FsPath::FsPath;
    private import FileScope_GlobEnumerator::GlobEnumerator;
    private import FileScope_OutputWriter::OutputWriter;
    private import FileScope_InPlaceRewriter::InPlaceRewriter;
    private import FileScope_TreeDeleter::TreeDeleter;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_PathWalker::PathWalker;
    private import SoftwareItemMetadata::*;

    part def Scope {
        doc /* The public entry point: resolves, checks, opens, globs, writes, and deletes through one scope. (Planned; documented in the Policy subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/policy.md");
            verificationFiles = ("docs/verification/file-scope/policy.md");
            requirementFiles = ("docs/reqstream/file-scope/policy.yaml");
        }
    }

    // Collaborators that the decision or entry point delegates to.
    dependency Scope to ScopeOptions;
    dependency Scope to RootSet;
    dependency Scope to AccessEvaluator;
    dependency Scope to FsPath;
    dependency Scope to GlobEnumerator;
    dependency Scope to OutputWriter;
    dependency Scope to InPlaceRewriter;
    dependency Scope to TreeDeleter;
    dependency Scope to FileSystemPrimitives;
    dependency Scope to PathErrors;
    dependency Scope to PathWalker;
}
