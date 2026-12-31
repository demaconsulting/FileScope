package FileScope_ManagedPrimitives {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def ManagedPrimitives {
        doc /* Name-based implementation on System.IO for platforms without a native implementation and for contained scopes that explicitly accept reduced guarantees; reports no race-safe capability and never classifies a file system as local. Write side: name-based CreateNew, CreateDirectory, Move, and Delete through System.IO (a move that must not replace fails closed, because .NET has no exclusive rename, unless the destination exists; only a replacing move of a file or link name is made), including the removal of an empty folder and the conditional deletion by path; a file flush through its handle and no folder flush. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Primitives/ManagedPrimitives.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Primitives/ManagedPrimitivesTests.cs");
            designFiles = ("docs/design/file-scope/primitives/managed-primitives.md");
            verificationFiles = ("docs/verification/file-scope/primitives/managed-primitives.md");
            requirementFiles = ("docs/reqstream/file-scope/primitives/managed-primitives.yaml");
        }

        port provided : PrimitivesApi;
    }

    // The interface this implementation provides.
    dependency ManagedPrimitives to FileSystemPrimitives;

    // The lexical rules of the current platform and the identity rule that derives an identity from the real path.
    dependency ManagedPrimitives to FileScope_PathSyntax::PathSyntax;
    dependency ManagedPrimitives to FileScope_PathIdentity::PathIdentity;

    // The native name contract it enforces before it joins a name to a folder path.
    dependency ManagedPrimitives to FileScope_NativeComponent::NativeComponent;
}
