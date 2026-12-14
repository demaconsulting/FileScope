package FileScope_ScratchDirectory {
    private import FileScope_Scope::Scope;
    private import FileScope_FsPath::FsPath;
    private import FileScope_LinkCreator::LinkCreator;
    private import SoftwareItemMetadata::*;

    part def ScratchDirectory {
        doc /* A unique folder under the system temporary folder with a trusted scope and relative-path resolver over it (portable names by default, the platform's own naming rules through NativePathOf), write and folder helpers (Write, WriteText, CreateFolder) that return the full path, link fixtures for tests (TryCreateLink for hard links, junctions, and symbolic links below the folder, CanCreateLink probing the machine, IsLinkRequired for the FILESCOPE_REQUIRE_LINKS convention, RequireLink as the framework-neutral gate that returns, fails with InvalidOperationException, or throws LinkUnavailableException for a skip, and the LinkKind enumeration), deleted as a tree without following links on disposal (never throwing, and kept when DEMA_KEEP_TEMP is 1). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Writing/ScratchDirectory.cs", "src/DemaConsulting.FileScope/Writing/LinkKind.cs", "src/DemaConsulting.FileScope/Writing/LinkUnavailableException.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Writing/ScratchDirectoryTests.cs");
            designFiles = ("docs/design/file-scope/writing/scratch-directory.md");
            verificationFiles = ("docs/verification/file-scope/writing/scratch-directory.md");
            requirementFiles = ("docs/reqstream/file-scope/writing/scratch-directory.yaml");
        }
    }

    // The scope that serves as the workspace and deletes the folder through the tree deleter.
    dependency ScratchDirectory to Scope;

    // Resolving a relative path below the folder.
    dependency ScratchDirectory to FsPath;

    // Creating link fixtures with operating-system calls.
    dependency ScratchDirectory to LinkCreator;
}
