package FileScope {
    public import FileScope_PathsSubsystem::*;
    public import FileScope_PolicySubsystem::*;
    public import FileScope_PrimitivesSubsystem::*;
    public import FileScope_GlobSubsystem::*;
    public import FileScope_TraversalSubsystem::*;
    public import FileScope_WritingSubsystem::*;
    public import FileScope_ResourcesSubsystem::*;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    doc
    /*
     * FileScope is the DemaConsulting.FileScope library: one consistent, safe way for tools, agent hosts, and
     * their tests to resolve paths, match globs, apply a link and containment policy, and read and write files.
     */

    part def FileScopeSystem {
        doc /* The FileScope system as a whole. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/NamespaceDoc.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/FileScopeTests.cs", "test/DemaConsulting.FileScope.Tests/FileScopeTests.Resources.cs");
            designFiles = ("docs/design/file-scope.md");
            verificationFiles = ("docs/verification/file-scope.md");
            requirementFiles = ("docs/reqstream/file-scope.yaml");
        }

        port pathApi : PathApi;
        port scopeApi : ScopeApi;
        port globApi : GlobApi;
        port outputApi : OutputApi;
        port resourcesApi : ResourcesApi;

        part paths : PathsSubsystem;
        part policy : PolicySubsystem;
        part primitives : PrimitivesSubsystem;
        part glob : GlobSubsystem;
        part traversal : TraversalSubsystem;
        part writing : WritingSubsystem;
        part resources : ResourcesSubsystem;
    }
}
