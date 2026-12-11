package FileScope_LinkCreator {
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def LinkCreator {
        doc /* Creates hard links, Windows junctions, and symbolic links with direct operating-system calls (CreateHardLinkW, link, and a mount-point reparse point set with DeviceIoControl) and no process, reporting every refusal as a reason, and finds a link between a root and a path as a fixture-safety guard. Internal; the public face is ScratchDirectory.TryCreateLink, CanCreateLink, and the LinkKind enumeration. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Writing/LinkCreator.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Writing/LinkCreatorTests.cs");
            designFiles = ("docs/design/file-scope/writing/link-creator.md");
            verificationFiles = ("docs/verification/file-scope/writing/link-creator.md");
            requirementFiles = ("docs/reqstream/file-scope/writing/link-creator.yaml");
        }
    }

    // The real spelling of a junction target.
    dependency LinkCreator to FileSystemPrimitives;
}
