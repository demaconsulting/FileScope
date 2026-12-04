package FileScope_GlobEnumerator {
    private import FileScope_PatternList::PatternList;
    private import FileScope_PatternSplitter::PatternSplitter;
    private import FileScope_TreeWalker::TreeWalker;
    private import FileScope_PathIdentity::PathIdentity;
    private import FileScope_FsPath::FsPath;
    private import SoftwareItemMetadata::*;

    part def GlobEnumerator {
        doc /* Evaluates a pattern list against the file system and returns sorted, deduplicated matches with counts and diagnostics. (Planned; documented in the Traversal subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/traversal.md");
            verificationFiles = ("docs/verification/file-scope/traversal.md");
            requirementFiles = ("docs/reqstream/file-scope/traversal.yaml");
        }
    }

    // Collaborators used to walk, decide, and report.
    dependency GlobEnumerator to PatternList;
    dependency GlobEnumerator to PatternSplitter;
    dependency GlobEnumerator to TreeWalker;
    dependency GlobEnumerator to PathIdentity;
    dependency GlobEnumerator to FsPath;
}
