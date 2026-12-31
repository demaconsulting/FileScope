package FileScope_PathsSubsystem {
    public import FileScope_PathSyntax::*;
    public import FileScope_PathNormalizer::*;
    public import FileScope_PathIdentity::*;
    public import FileScope_PathErrors::*;
    public import FileScope_FsPath::*;
    public import FileScope_PortableName::*;
    public import FileScope_NativeComponent::*;
    public import FileScope_ConfigLocator::*;
    public import FileScope_VariableExpander::*;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def PathsSubsystem {
        doc /* Lexical path model: classification, normalization, joining, resolution against an explicit base, identity comparison, portable names, the contract of a native name component, configuration discovery, variable expansion, and input faults. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.FileScope.Tests/Paths/PathsSubsystemTests.cs");
            designFiles = ("docs/design/file-scope/paths.md");
            verificationFiles = ("docs/verification/file-scope/paths.md");
            requirementFiles = ("docs/reqstream/file-scope/paths.yaml");
        }

        port api : PathApi;

        part pathSyntax : PathSyntax;
        part pathNormalizer : PathNormalizer;
        part pathIdentity : PathIdentity;
        part pathErrors : PathErrors;
        part fsPath : FsPath;
        part portableName : PortableName;
        part nativeComponent : NativeComponent;
        part configLocator : ConfigLocator;
        part variableExpander : VariableExpander;
    }
}
