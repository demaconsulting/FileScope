package FileScope_FsPath {
    private import FileScope_PathSyntax::PathSyntax;
    private import FileScope_PathNormalizer::PathNormalizer;
    private import FileScope_PathIdentity::PathIdentity;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_PortableName::PortableName;
    private import FileScope_FileSystemPrimitives::FileSystemPrimitives;
    private import SoftwareItemMetadata::*;

    part def FsPath {
        doc /* Public path operations: Join, Normalize, Classify, Resolve, IsUnder, ResolveUnder, TryResolveUnder, GetOnDiskCase, and ToForwardSlashes, plus the internal relative resolution under the platform's own naming rules (ResolveUnderNative). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Paths/FsPath.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Paths/FsPathTests.cs");
            designFiles = ("docs/design/file-scope/paths/fs-path.md");
            verificationFiles = ("docs/verification/file-scope/paths/fs-path.md");
            requirementFiles = ("docs/reqstream/file-scope/paths/fs-path.yaml");
        }
    }

    // Lexical units it composes, PortableName for ResolveUnder segment checks, and the primitives for GetOnDiskCase.
    dependency FsPath to PathSyntax;
    dependency FsPath to PathNormalizer;
    dependency FsPath to PathIdentity;
    dependency FsPath to PathErrors;
    dependency FsPath to PortableName;
    dependency FsPath to FileSystemPrimitives;
}
