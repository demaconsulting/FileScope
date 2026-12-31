package FileScope_MacPrimitives {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PosixPrimitives::PosixPrimitives;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def MacPrimitives {
        doc /* macOS implementation: the shared POSIX operations, O_NOFOLLOW_ANY as the probed block-mode fast path that defers at a device change, the real path from proc_pidfdinfo, file-system locality classification by type-name allowlist and MNT_LOCAL, and mount identity by device number. Write side: the shared POSIX calls with the macOS flag values and stat layout, passing the variadic openat mode on the stack on Apple Arm64, the exclusive rename of a move with renameatx_np and RENAME_EXCL, and a folder flush with fcntl F_FULLFSYNC falling back to fsync. */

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

    // The native name contract it checks a relative path against before the kernel's whole-path resolve.
    dependency MacPrimitives to FileScope_NativeComponent::NativeComponent;
}
