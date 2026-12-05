package FileScope_ScopeOptions {
    private import SoftwareItemMetadata::*;

    part def ScopeOptions {
        doc /* The caller's description of a scope: base folder, roots, link mode, write access, deny patterns, and reduced-guarantee opt-in. Its LinkMode enumeration is implemented; the ScopeOptions record is planned and documented in the Policy subsystem design. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Policy/LinkMode.cs");
            designFiles = ("docs/design/file-scope/policy.md");
            verificationFiles = ("docs/verification/file-scope/policy.md");
            requirementFiles = ("docs/reqstream/file-scope/policy.yaml");
        }
    }
}
