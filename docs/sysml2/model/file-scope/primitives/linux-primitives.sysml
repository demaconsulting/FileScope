package FileScope_LinuxPrimitives {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def LinuxPrimitives {
        doc /* Linux implementation using openat2 with a component-walk fallback, /proc/self/fd, and fstat. (Planned; documented in the Primitives subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/primitives.md");
            verificationFiles = ("docs/verification/file-scope/primitives.md");
            requirementFiles = ("docs/reqstream/file-scope/primitives.yaml");
        }

        port provided : PrimitivesApi;
    }

    // The interface this implementation provides.
    dependency LinuxPrimitives to FileSystemPrimitives;
}
