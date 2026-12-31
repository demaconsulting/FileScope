package FileScope_LinuxPrimitives {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_PosixPrimitives::PosixPrimitives;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def LinuxPrimitives {
        doc /* Linux implementation: the shared POSIX operations, openat2 as the probed kernel fast path that never crosses a mount point, the real path from /proc/self/fd, file-system locality classification by an fstatfs f_type allowlist, and mount identity by statx STATX_MNT_ID or /proc/self/fdinfo mnt_id. Write side: the shared POSIX calls with the Linux flag values and stat layout, and the exclusive rename of a move, renameat2 with RENAME_NOREPLACE through syscall (316 on x64, 276 on Arm64). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Primitives/LinuxPrimitives.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Primitives/LinuxPrimitivesTests.cs");
            designFiles = ("docs/design/file-scope/primitives/linux-primitives.md");
            verificationFiles = ("docs/verification/file-scope/primitives/linux-primitives.md");
            requirementFiles = ("docs/reqstream/file-scope/primitives/linux-primitives.yaml");
        }

        port provided : PrimitivesApi;
    }

    // The interface this implementation provides, and the shared POSIX base it derives from.
    dependency LinuxPrimitives to FileSystemPrimitives;
    dependency LinuxPrimitives to PosixPrimitives;

    // The native name contract it checks a relative path against before the kernel's whole-path resolve.
    dependency LinuxPrimitives to FileScope_NativeComponent::NativeComponent;
}
