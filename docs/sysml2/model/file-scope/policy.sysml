package FileScope_PolicySubsystem {
    public import FileScope_ScopeOptions::*;
    public import FileScope_RootSet::*;
    public import FileScope_AccessEvaluator::*;
    public import FileScope_DenyRules::*;
    public import FileScope_PathWalker::*;
    public import FileScope_Scope::*;
    public import FileScope_FileAccessCommandLine::*;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def PolicySubsystem {
        doc /* Scopes: base folder, roots, link mode, access rules (read-only access and deny patterns), the access decision, and the shared command-line options. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.FileScope.Tests/Policy/PolicySubsystemTests.cs");
            designFiles = ("docs/design/file-scope/policy.md");
            verificationFiles = ("docs/verification/file-scope/policy.md");
            requirementFiles = ("docs/reqstream/file-scope/policy.yaml");
        }

        port api : ScopeApi;

        part scopeOptions : ScopeOptions;
        part rootSet : RootSet;
        part accessEvaluator : AccessEvaluator;
        part denyRules : DenyRules;
        part pathWalker : PathWalker;
        part scope : Scope;
        part fileAccessCommandLine : FileAccessCommandLine;
    }
}
