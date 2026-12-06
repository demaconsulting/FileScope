package FileScope_ScopeOptions {
    private import SoftwareItemMetadata::*;

    part def ScopeOptions {
        doc /* The caller's description of a scope: base folder, link mode, roots, read-only access, hard-link allowance, and reduced-guarantee opt-in, with the LinkMode and ScopeAccess enumerations. Deny patterns arrive with the Glob subsystem. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Policy/ScopeOptions.cs", "src/DemaConsulting.FileScope/Policy/LinkMode.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Policy/ScopeOptionsTests.cs");
            designFiles = ("docs/design/file-scope/policy/scope-options.md");
            verificationFiles = ("docs/verification/file-scope/policy/scope-options.md");
            requirementFiles = ("docs/reqstream/file-scope/policy/scope-options.yaml");
        }
    }
}
