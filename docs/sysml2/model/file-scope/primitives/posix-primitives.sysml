package FileScope_PosixPrimitives {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def PosixPrimitives {
        doc /* Abstract base of the Linux and macOS implementations: the openat family with O_NOFOLLOW (and, only to pass through a folder that denies reading but allows searching, a search-only retry with O_PATH on Linux or O_SEARCH on macOS 13 and later), readlinkat, fstat, fstatat (entries of unknown type classified from metadata, never opened), and fdopendir/readdir, with the platform differences supplied by the derived units. Write side: openat with O_CREAT, O_EXCL, and O_NOFOLLOW (mode never above the request), mkdirat, renameat (also the replacing rename of a move), the move of one name between two folder descriptors (an exclusive rename for a move that must not replace, failing closed with no check-then-rename where the file system or kernel has none, the errors classified as exists, missing, another device, or an invalid target), unlinkat (with AT_REMOVEDIR for an empty folder), and fchmod relative to a folder descriptor, and a conditional deletion that compares the name's fstatat metadata with the inspected file immediately before unlinkat, and a deletion decided on a name's metadata that reads the name again immediately before unlinkat, as the move reads both names before its rename; fsync of a folder descriptor for a durable write (EINTR retried; EINVAL, ENOTSUP/EOPNOTSUPP, and ENOSYS ignored). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Primitives/PosixPrimitives.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Primitives/PosixPrimitivesTests.cs");
            designFiles = ("docs/design/file-scope/primitives/posix-primitives.md");
            verificationFiles = ("docs/verification/file-scope/primitives/posix-primitives.md");
            requirementFiles = ("docs/reqstream/file-scope/primitives/posix-primitives.yaml");
        }
    }

    // The interface and value types it implements.
    dependency PosixPrimitives to FileSystemPrimitives;

    // The POSIX lexical rules it reports.
    dependency PosixPrimitives to FileScope_PathSyntax::PathSyntax;

    // The native name contract it enforces before every system call.
    dependency PosixPrimitives to FileScope_NativeComponent::NativeComponent;
}
