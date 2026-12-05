package FileScope_FileAccessCommandLine {
    private import FileScope_Scope::Scope;
    private import FileScope_ScopeOptions::ScopeOptions;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def FileAccessCommandLine {
        doc /* Parses and validates the shared --file-access and --allow-root options and builds the scope of a tool run. (Planned; documented in the Policy subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/policy.md");
            verificationFiles = ("docs/verification/file-scope/policy.md");
            requirementFiles = ("docs/reqstream/file-scope/policy.yaml");
        }
    }

    // Collaborators that the decision or entry point delegates to.
    dependency FileAccessCommandLine to Scope;
    dependency FileAccessCommandLine to ScopeOptions;
    dependency FileAccessCommandLine to PathErrors;
}
