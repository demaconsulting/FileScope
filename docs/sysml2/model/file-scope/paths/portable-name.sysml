package FileScope_PortableName {
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def PortableName {
        doc /* Validates generated name segments against one portable rule and maps text to portable names. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Paths/PortableName.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Paths/PortableNameTests.cs");
            designFiles = ("docs/design/file-scope/paths/portable-name.md");
            verificationFiles = ("docs/verification/file-scope/paths/portable-name.md");
            requirementFiles = ("docs/reqstream/file-scope/paths/portable-name.yaml");
        }
    }

    // Reports the reason a name is not portable as a PathFault.
    dependency PortableName to PathErrors;
}
