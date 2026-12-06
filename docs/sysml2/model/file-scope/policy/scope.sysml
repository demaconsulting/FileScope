package FileScope_Scope {
    private import FileScope_ScopeOptions::ScopeOptions;
    private import FileScope_RootSet::RootSet;
    private import FileScope_AccessEvaluator::AccessEvaluator;
    private import FileScope_FsPath::FsPath;
    private import FileScope_GlobEnumerator::GlobEnumerator;
    private import FileScope_ParentWalker::ParentWalker;
    private import FileScope_OutputWriter::OutputWriter;
    private import FileScope_InPlaceRewriter::InPlaceRewriter;
    private import FileScope_TreeDeleter::TreeDeleter;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_ManagedPrimitives::ManagedPrimitives;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_PathWalker::PathWalker;
    private import SoftwareItemMetadata::*;

    part def Scope {
        doc /* The public entry point: creates a scope (failing closed in the contained modes), and resolves, checks, reads, lists, queries, writes, creates, and deletes through it, reporting on every operation whether its guarantee was reduced. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Policy/Scope.cs", "src/DemaConsulting.FileScope/Policy/ScopedFile.cs", "src/DemaConsulting.FileScope/Policy/ScopedEntry.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Policy/ScopeTests.cs", "test/DemaConsulting.FileScope.Tests/Policy/ScopeRaceTests.cs");
            designFiles = ("docs/design/file-scope/policy/scope.md");
            verificationFiles = ("docs/verification/file-scope/policy/scope.md");
            requirementFiles = ("docs/reqstream/file-scope/policy/scope.yaml");
        }
    }

    // Collaborators that the entry point delegates to.
    dependency Scope to ScopeOptions;
    dependency Scope to RootSet;
    dependency Scope to AccessEvaluator;
    dependency Scope to FsPath;
    dependency Scope to ParentWalker;
    dependency Scope to OutputWriter;
    dependency Scope to FileSystemPrimitives;
    dependency Scope to ManagedPrimitives;
    dependency Scope to PathErrors;
    dependency Scope to PathWalker;

    // Glob patterns are evaluated through the Traversal subsystem.
    dependency Scope to GlobEnumerator;

    // Planned: in-place rewriting and tree deletion arrive with later steps.
    dependency Scope to InPlaceRewriter;
    dependency Scope to TreeDeleter;
}
