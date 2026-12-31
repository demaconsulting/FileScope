package FileScope_ParentWalker {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_PathWalker::PathWalker;
    private import FileScope_PortableName::PortableName;
    private import FileScope_ScopeOptions::ScopeOptions;
    private import SoftwareItemMetadata::*;

    part def ParentWalker {
        doc /* Reaches, and when asked creates, the folder that holds a change's target through the PathWalker from the held root, and returns it as a verified open handle with the final name and the root and segments it was reached under; for a write (ReachWriteTarget) also resolves a link at the final name by the scope's link mode (refused at Block, the target's folder and name at Within, the name itself at Follow), creating no folder from a link's text, and marks a target reached through a link; when asked, returns a root spelled directly as a root outcome with no folder instead of refusing it; also reaches a folder that is itself the target (for the stale-temporary cleanup) the same way; refuses a target or folder that is a file root, and, for a caller that cannot report a reduction, a root that runs with reduced guarantees, before any folder is opened (the gates; Gate decides the gates of one path without walking, so that an operation with two paths, a move, decides both before it walks either); a reach can also call a step of the caller once, after the walk and the final-name rule and before the first folder it creates (ReachGated), so that a move refused by a decision creates no folder; then walks with the first fault winning (a link whose own name a deny pattern refuses is Denied before the level refuses the link), and judges the final name's Windows rules after the walk and before the deny patterns decide the final name, then a link at the final name, and all before the first folder it creates (the one fixed fault order of decision C14, rule G7, with the deny step of decision C17; the rules of the name's entry and the roots come after the reach, from the caller; a final name that a deny pattern matches, whether or not it exists, and, for a missing chain of folders, the whole chain with the final name decided once before the first folder is created); when durable, flushes the parent of every folder it creates. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Writing/ParentWalker.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Writing/ParentWalkerTests.cs");
            designFiles = ("docs/design/file-scope/writing/parent-walker.md");
            verificationFiles = ("docs/verification/file-scope/writing/parent-walker.md");
            requirementFiles = ("docs/reqstream/file-scope/writing/parent-walker.yaml");
        }
    }

    // The walk that applies the link mode to every folder, and through it the roots and the decision unit.
    dependency ParentWalker to PathWalker;

    // Relative folder creation.
    dependency ParentWalker to FileSystemPrimitives;

    // Faults and decisions.
    dependency ParentWalker to PathErrors;

    // The reserved device names refused as final names under Windows rules.
    dependency ParentWalker to PortableName;

    // The Durability of the scope, which decides whether the parent of every created folder is flushed.
    dependency ParentWalker to ScopeOptions;
}