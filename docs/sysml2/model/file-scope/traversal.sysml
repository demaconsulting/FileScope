package FileScope_TraversalSubsystem {
    public import FileScope_VisitedSet::*;
    public import FileScope_TreeWalker::*;
    public import FileScope_GlobEnumerator::*;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def TraversalSubsystem {
        doc /* Walks folders for patterns and listings with link handling, cycle safety, pruning, ordering, and reporting. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/traversal.md");
            verificationFiles = ("docs/verification/file-scope/traversal.md");
            requirementFiles = ("docs/reqstream/file-scope/traversal.yaml");
        }

        part visitedSet : VisitedSet;
        part treeWalker : TreeWalker;
        part globEnumerator : GlobEnumerator;
    }
}
