package FileScope_AccessEvaluator {
    private import FileScope_RootSet::RootSet;
    private import FileScope_ScopeOptions::ScopeOptions;
    private import FileScope_PatternList::PatternList;
    private import FileScope_FsPath::FsPath;
    private import FileScope_PathSyntax::PathSyntax;
    private import FileScope_PathNormalizer::PathNormalizer;
    private import FileScope_PathIdentity::PathIdentity;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def AccessEvaluator {
        doc /* Decides whether a written path, a link met by a walk (refused in block mode naming its written path), an opened entry (including a file inspected for a conditional deletion, decided as a read; an entry reached through a file root must be a regular file and the file the root was created with, by identity), a change (refused for a file root, including a link's target that is the file of a file root, and for a read-only scope), and the name a write replaces (a hard-linked file refused unless hard links are allowed, a link that appeared after the target was reached refused as changed), the entry at a name that an operation acts on without following it (a link refused at Block and a hard-linked file refused unless hard links are allowed, decision C14, rules G1 and G2), the creation of a folder (one place where deny patterns will decide, allowing every name until they exist), and the two ends of a move (a second place where deny patterns will decide, re-checking both the source and the destination, allowing every pair of ends until they exist, decision C15), and the entry that an operation deletes, replaces, or moves (refused when it is a root, the file of a file root, or, for an entry removed or moved as a whole, a folder that holds a root, decided by identity and never by path text, decision C16) are allowed under the scope's link mode, roots, and access. */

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

    // Planned: deny patterns arrive with the Glob subsystem.
    dependency AccessEvaluator to PatternList;
}
