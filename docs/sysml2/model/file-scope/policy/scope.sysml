package FileScope_Scope {
    private import FileScope_ScopeOptions::ScopeOptions;
    private import FileScope_RootSet::RootSet;
    private import FileScope_AccessEvaluator::AccessEvaluator;
    private import FileScope_FsPath::FsPath;
    private import FileScope_GlobEnumerator::GlobEnumerator;
    private import FileScope_ParentWalker::ParentWalker;
    private import FileScope_OutputWriter::OutputWriter;
    private import FileScope_AtomicWriteStream::AtomicWriteStream;
    private import FileScope_TreeDeleter::TreeDeleter;
    private import FileScope_FileId::FileId;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_ManagedPrimitives::ManagedPrimitives;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_PathWalker::PathWalker;
    private import SoftwareItemMetadata::*;

    part def Scope {
        doc /* The public entry point: creates a scope (failing closed in the contained modes), and resolves, checks, reads, lists, queries (kind, identity, real path, and non-throwing existence answers), writes (whole, streamed, or as a write-only replace-at-open stream for a log written entry by entry), creates, and deletes (a file, an empty folder, a file accepted by the caller's inspection of it, a tree, or the stale temporary files of killed writes, whose stable name pattern it recognizes) through it, reporting on every operation whether its guarantee was reduced. */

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
    dependency Scope to AtomicWriteStream;
    dependency Scope to TreeDeleter;
    dependency Scope to FileId;
    dependency Scope to FileSystemPrimitives;
    dependency Scope to ManagedPrimitives;
    dependency Scope to PathErrors;
    dependency Scope to PathWalker;

    // Glob patterns are evaluated through the Traversal subsystem.
    dependency Scope to GlobEnumerator;
}
