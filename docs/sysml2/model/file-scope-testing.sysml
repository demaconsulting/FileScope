package FileScopeTesting {
    public import FileScopeTesting_TempWorkspace::*;
    public import FileScopeTesting_TempFile::*;
    public import FileScopeTesting_TestPaths::*;
    public import FileScopeTesting_Fixtures::*;
    public import FileScopeTesting_LinkFactory::*;
    public import FileScopeTesting_Permissions::*;
    public import FileScopeTesting_CliRunner::*;
    public import FileScopeTesting_LongPath::*;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    doc
    /*
     * FileScopeTesting is the DemaConsulting.FileScope.Testing package: test helpers for temporary workspaces,
     * fixtures, links, permissions, and out-of-process runs, built on the FileScope library.
     */

    part def FileScopeTestingSystem {
        doc /* The FileScope.Testing system as a whole; it depends on the FileScope system and no test framework. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope-testing.md");
            verificationFiles = ("docs/verification/file-scope-testing.md");
            requirementFiles = ("docs/reqstream/file-scope-testing.yaml");
        }

        port api : TestingApi;

        part tempWorkspace : TempWorkspace;
        part tempFile : TempFile;
        part testPaths : TestPaths;
        part fixtures : Fixtures;
        part linkFactory : LinkFactory;
        part permissions : Permissions;
        part cliRunner : CliRunner;
        part longPath : LongPath;
    }

    // The testing package is built on the public API of the core library.
    dependency FileScopeTestingSystem to FileScope::FileScopeSystem;
}
