package FileScope_PathWalker {
    private import FileScope_AccessEvaluator::AccessEvaluator;
    private import FileScope_RootSet::RootSet;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def PathWalker {
        doc /* The shared handle-based resolution walk that applies the link mode on every operating system, using kernel fast paths only to refuse or defer. (Planned; documented in the Policy subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/policy.md");
            verificationFiles = ("docs/verification/file-scope/policy.md");
            requirementFiles = ("docs/reqstream/file-scope/policy.yaml");
        }
    }

    // Collaborators that the walk asks for decisions, root handles, faults, and policy-free primitives.
    dependency PathWalker to AccessEvaluator;
    dependency PathWalker to RootSet;
    dependency PathWalker to PathErrors;
    dependency PathWalker to FileSystemPrimitives;
}