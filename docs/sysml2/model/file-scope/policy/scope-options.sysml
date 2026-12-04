package FileScope_ScopeOptions {
    private import SoftwareItemMetadata::*;

    part def ScopeOptions {
        doc /* The caller's description of a scope: base folder, roots, link mode, write access, deny patterns, and reduced-guarantee opt-in. (Planned; documented in the Policy subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/policy.md");
            verificationFiles = ("docs/verification/file-scope/policy.md");
            requirementFiles = ("docs/reqstream/file-scope/policy.yaml");
        }
    }
}
