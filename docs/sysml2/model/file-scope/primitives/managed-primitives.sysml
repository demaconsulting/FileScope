package FileScope_ManagedPrimitives {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def ManagedPrimitives {
        doc /* Name-based implementation on System.IO for platforms without a native implementation and for scopes that explicitly accept reduced guarantees. (Planned; documented in the Primitives subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/primitives.md");
            verificationFiles = ("docs/verification/file-scope/primitives.md");
            requirementFiles = ("docs/reqstream/file-scope/primitives.yaml");
        }

        port provided : PrimitivesApi;
    }

    // The interface this implementation provides.
    dependency ManagedPrimitives to FileSystemPrimitives;
}
