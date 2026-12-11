package FileScope_PrimitivesSubsystem {
    public import FileScope_FileSystemPrimitives::*;
    public import FileScope_PosixPrimitives::*;
    public import FileScope_WindowsPrimitives::*;
    public import FileScope_LinuxPrimitives::*;
    public import FileScope_MacPrimitives::*;
    public import FileScope_ManagedPrimitives::*;
    public import FileScope_FileId::*;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def PrimitivesSubsystem {
        doc /* The operating-system layer: handle-based, race-safe file-system operations behind one substitutable interface. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.FileScope.Tests/Primitives/PrimitivesSubsystemTests.cs");
            designFiles = ("docs/design/file-scope/primitives.md");
            verificationFiles = ("docs/verification/file-scope/primitives.md");
            requirementFiles = ("docs/reqstream/file-scope/primitives.yaml");
        }

        port operations : PrimitivesApi;

        part fileSystemPrimitives : FileSystemPrimitives;
        part posixPrimitives : PosixPrimitives;
        part windowsPrimitives : WindowsPrimitives;
        part linuxPrimitives : LinuxPrimitives;
        part macPrimitives : MacPrimitives;
        part managedPrimitives : ManagedPrimitives;
        part fileId : FileId;
    }
}
