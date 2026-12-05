package FileScope_MacPrimitives {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PosixPrimitives::PosixPrimitives;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def MacPrimitives {
        doc /* macOS implementation: the shared POSIX operations, O_NOFOLLOW_ANY as the probed block-mode fast path, the real path from proc_pidfdinfo, and network detection by file-system type name. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Primitives/MacPrimitives.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Primitives/MacPrimitivesTests.cs");
            designFiles = ("docs/design/file-scope/primitives/mac-primitives.md");
            verificationFiles = ("docs/verification/file-scope/primitives/mac-primitives.md");
            requirementFiles = ("docs/reqstream/file-scope/primitives/mac-primitives.yaml");
        }

        port provided : PrimitivesApi;
    }

    // The interface this implementation provides, and the shared POSIX base it derives from.
    dependency MacPrimitives to FileSystemPrimitives;
    dependency MacPrimitives to PosixPrimitives;
}
