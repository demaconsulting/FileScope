package FileScope_WindowsPrimitives {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def WindowsPrimitives {
        doc /* Windows implementation: CreateFileW root opens (attribute-only access for a path whose facts alone are read), NtCreateFile relative opens (attribute-only for the facts intent) with FILE_OPEN_REPARSE_POINT and pinning, name-surrogate link classification, final-path, identity, mount identity (volume serial number), file-system locality (allowlisted file-system name, device type, remote checks), and listing queries on the handle. Write side: exclusive creation with NtCreateFile FILE_CREATE, rename and deletion of the open handle with NtSetInformationFile, the move of one name by opening the source relative to its held folder without following it, comparing its identity with the entry decided on, and renaming that handle into the destination folder (POSIX semantics, replacing only when asked, never copying between volumes), removal of an empty folder through a handle opened on it, and a conditional deletion that holds the file with read and delete access sharing reading only and deletes it through that handle; a file flush with FlushFileBuffers and no folder flush, which Windows offers no standard user. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Primitives/WindowsPrimitives.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Primitives/WindowsPrimitivesTests.cs");
            designFiles = ("docs/design/file-scope/primitives/windows-primitives.md");
            verificationFiles = ("docs/verification/file-scope/primitives/windows-primitives.md");
            requirementFiles = ("docs/reqstream/file-scope/primitives/windows-primitives.yaml");
        }

        port provided : PrimitivesApi;
    }

    // The interface this implementation provides.
    dependency WindowsPrimitives to FileSystemPrimitives;

    // The Windows lexical rules it reports.
    dependency WindowsPrimitives to FileScope_PathSyntax::PathSyntax;

    // The native name contract it enforces before every native call.
    dependency WindowsPrimitives to FileScope_NativeComponent::NativeComponent;
}
