package FileScope_Scope {
    private import FileScope_ScopeOptions::ScopeOptions;
    private import FileScope_RootSet::RootSet;
    private import FileScope_AccessEvaluator::AccessEvaluator;
    private import FileScope_DenyRules::DenyRules;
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
    private import FileScope_ScopeResolution::ScopeResolution;
    private import SoftwareItemMetadata::*;

    part def Scope {
        doc /* The public entry point: creates a scope (failing closed in the contained modes), and resolves, checks (lexically, for a write too), reads, lists, queries (kind, identity, real path, and non-throwing existence answers), writes (whole, streamed, or as a write-only replace-at-open stream for a log written entry by entry; a link at the written name follows the link mode, decision C13; a read-only scope refuses a change as a gate before any walk, and several faults of one operation of any kind are reported in the one fixed order of decision C14, rule G7: the gates, the walk, the final name, the rules of the name's entry, and the operation's own checks, a move deciding the name rules of both its ends before a missing source; no operation deletes, replaces, or moves a root, the file of a file root, or a folder that holds a root, which a deletion, a conditional deletion, a replacing write, a tree deletion, and a move all refuse by identity (decision C16); AllowHardLinks and AcceptReducedGuarantees have nothing to decide in the follow mode and are ignored there), creates (a file exclusively, or a folder and its missing parents, reporting whether the folder was created, decision C15), moves (a file, a folder, or a link as a name, with Move and TryMove: never followed and never copied, the missing destination folders created, an existing destination refused unless the caller asks and it is a file or a link name, which is then replaced as a name, a link at either name refused at Block, a root or a folder holding a root refused by identity, a read-only scope refused, another mounted file system refused, decision C15), and deletes (a file or link, a link refused at Block and a hard-linked name refused unless hard links are allowed, decision C14; an empty folder, a file accepted by the caller's inspection of it, a tree (its top name decided as a deletion decides it, a hard-linked file refused unless hard links are allowed, before the roots; a link inside it, or at its path, removed as a name at Within and Follow and refused at Block before anything is removed, decision C18; a hard-linked file inside it removed as a name), or the stale temporary files of killed writes, whose stable name pattern it recognizes) through it, reporting on every operation whether its guarantee was reduced; also a resolver of references (IResourceResolver.TryOpen), which opens what a document refers to with the decisions of an ordinary read; compiles the deny patterns of its options when it is created (refused with InvalidOption at the follow level and with InvalidPattern for a pattern that could never match, before any root is opened), applies them to every operation as a refusal with Denied, leaves the denied entries out of a listing and reports them as Refused diagnostics of the listing, and leaves the lexical check to the path text alone, which cannot see the real path of an entry (decision C17). */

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
    // The deny patterns of the options are compiled when the scope is created (invalid ones refused, and refused at the follow level).
    dependency Scope to DenyRules;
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

    // Scope.TryOpen implements IResourceResolver through the Resources subsystem's mapping of a reference to a path.
    dependency Scope to ScopeResolution;
}
