package FileScope_FileSystemPrimitives {
    private import SoftwareItemMetadata::*;

    part def FileSystemPrimitives {
        doc /* The internal primitive interface, the handle and fact types, the capability flags, and the selection of the platform implementation. Defines the write side too: exclusive creation, one-step replacement, single deletion, removal of a name only while it still holds the entry decided on from its metadata (the deleting handle verifies it on Windows, a re-read immediately before the removal elsewhere), removal of one tree entry, removal of an empty folder decided on the entry, the move of one name (a file, a folder, or a link as a link) from one open folder to another in one step relative to both folders, exclusive unless it replaces, never copying between mounted file systems (decision C15), deletion of an opened and inspected file only while its name holds it, permissions, the metadata of a name without opening it, writing through an owned handle, and flushing a file (shared by every implementation) or a folder to storage for a durable write. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Primitives/FileSystemPrimitives.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Primitives/FileSystemPrimitivesTests.cs");
            designFiles = ("docs/design/file-scope/primitives/file-system-primitives.md");
            verificationFiles = ("docs/verification/file-scope/primitives/file-system-primitives.md");
            requirementFiles = ("docs/reqstream/file-scope/primitives/file-system-primitives.yaml");
        }
    }

    // The lexical rules (PathRules) and link mode (LinkMode) that appear in the interface signatures; the platform
    // implementations it selects depend on this unit, so they are not imported here.
    dependency FileSystemPrimitives to FileScope_PathSyntax::PathSyntax;
    dependency FileSystemPrimitives to FileScope_ScopeOptions::ScopeOptions;
}
