package FileScope_ScopeOptions {
    private import SoftwareItemMetadata::*;

    part def ScopeOptions {
        doc /* The caller's description of a scope: base folder, link mode, roots (folders or single files), read-only access, hard-link allowance, reduced-guarantee opt-in, and the durability of atomic writes, with the LinkMode, ScopeAccess, and Durability enumerations, and the deny patterns (an immutable, value-compared list of glob patterns relative to the deepest root that grants an access, which only refuse; the follow level refuses them because it has no boundary to anchor them to). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Policy/ScopeOptions.cs", "src/DemaConsulting.FileScope/Policy/LinkMode.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Policy/ScopeOptionsTests.cs");
            designFiles = ("docs/design/file-scope/policy/scope-options.md");
            verificationFiles = ("docs/verification/file-scope/policy/scope-options.md");
            requirementFiles = ("docs/reqstream/file-scope/policy/scope-options.yaml");
        }
    }
}
