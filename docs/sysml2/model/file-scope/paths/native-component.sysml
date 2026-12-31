package FileScope_NativeComponent {
    private import FileScope_PathSyntax::PathSyntax;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def NativeComponent {
        doc /* The one contract of a single native name component: the name decided is the name acted on. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Paths/NativeComponent.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Paths/NativeComponentTests.cs");
            designFiles = ("docs/design/file-scope/paths/native-component.md");
            verificationFiles = ("docs/verification/file-scope/paths/native-component.md");
            requirementFiles = ("docs/reqstream/file-scope/paths/native-component.yaml");
        }
    }

    // Chooses its rule set by the PathRules that PathSyntax defines.
    dependency NativeComponent to PathSyntax;

    // Reports a violation as an InvalidName or TooLong fault and throws PathException.
    dependency NativeComponent to PathErrors;
}
