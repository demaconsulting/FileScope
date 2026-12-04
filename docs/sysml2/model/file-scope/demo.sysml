package FileScope_Demo {
    private import SoftwareItemMetadata::*;

    part def Demo {
        doc /* Placeholder greeting class carried over from the project template; replaced by the FileScope design. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Demo.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/DemoTests.cs");
            designFiles = ("docs/design/file-scope/demo.md");
            verificationFiles = ("docs/verification/file-scope/demo.md");
            requirementFiles = ("docs/reqstream/file-scope/demo.yaml");
        }
    }
}
