package FileScope_AccessEvaluator {
    private import FileScope_RootSet::RootSet;
    private import FileScope_ScopeOptions::ScopeOptions;
    private import FileScope_DenyRules::DenyRules;
    private import FileScope_FsPath::FsPath;
    private import FileScope_PathSyntax::PathSyntax;
    private import FileScope_PathNormalizer::PathNormalizer;
    private import FileScope_PathIdentity::PathIdentity;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def AccessEvaluator {
        doc /* Decides whether a written path, a link met by a walk (refused in block mode naming its written path, or with Denied when the deny patterns refuse the link's own name, asked before the link is refused), an opened entry (including a file inspected for a conditional deletion, decided as a read; an entry reached through a file root must be a regular file and the file the root was created with, by identity), a change (refused for a file root, including a link's target that is the file of a file root, and for a read-only scope), and the name a write replaces (a hard-linked file refused unless hard links are allowed, a link that appeared after the target was reached refused as changed), the entry at a name that an operation acts on without following it (a link refused at Block and a hard-linked file refused unless hard links are allowed, decision C14, rules G1, G2 and G7, also at the top name of a tree deletion, after a missing name and a kind that does not fit and before the roots rule), a link found inside a tree that is being deleted (refused at Block and allowed at Within and Follow, naming the link below the top folder, decision C18), the creation of a folder (decided by the deny patterns on the real path of the held folder read again immediately before the folder is created, decision C17), and the two ends of a move (re-checking both the source and the destination as it will be, including the folders still to be created, and, for a folder, scanning its subtree before and after the move, decisions C15 and C17), the real path of every opened entry (decided against the deny patterns at the end of the walk, after locality, change, and the outside-roots check and before the hard-link refusal and the spelling check, anchored to the deepest root that contains it, with the names a caller will use below a held folder, the names of a listing, and the subtree of a tree deletion decided the same way, and a name shaped like a short alias refused where an alias could name a denied entry, decision C17), and the entry that an operation deletes, replaces, or moves (refused when it is a root, the file of a file root, or, for an entry removed or moved as a whole, a folder that holds a root, decided by identity and never by path text, decision C16) are allowed under the scope's link mode, roots, and access. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Policy/AccessEvaluator.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Policy/AccessEvaluatorTests.cs");
            designFiles = ("docs/design/file-scope/policy/access-evaluator.md");
            verificationFiles = ("docs/verification/file-scope/policy/access-evaluator.md");
            requirementFiles = ("docs/reqstream/file-scope/policy/access-evaluator.yaml");
        }
    }

    // Collaborators that the decision delegates to.
    dependency AccessEvaluator to RootSet;
    dependency AccessEvaluator to ScopeOptions;
    dependency AccessEvaluator to FsPath;
    dependency AccessEvaluator to PathSyntax;
    dependency AccessEvaluator to PathNormalizer;
    dependency AccessEvaluator to PathIdentity;
    dependency AccessEvaluator to PathErrors;
    dependency AccessEvaluator to FileSystemPrimitives;

    // The native name contract that every component of a written path is checked against before a decision uses it.
    dependency AccessEvaluator to FileScope_NativeComponent::NativeComponent;

    // The deny patterns: the rules that match the key of a real path, a name, or a subtree and that scan a subtree.
    dependency AccessEvaluator to DenyRules;
}
