package FileScope {
    public import FileScope_Demo::*;
    private import SoftwareItemMetadata::*;

    doc
    /*
     * FileScope is a planned dependency-free .NET library that will give tools, agent hosts and their
     * tests one consistent, safe way to work with the file system.
     */

    part def FileScopeSystem {
        doc /* The FileScope system as a whole. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.FileScope.Tests/FileScopeTests.cs");
            designFiles = ("docs/design/file-scope.md");
            verificationFiles = ("docs/verification/file-scope.md");
            requirementFiles = ("docs/reqstream/file-scope.yaml");
        }

        part demo : Demo;
    }
}
