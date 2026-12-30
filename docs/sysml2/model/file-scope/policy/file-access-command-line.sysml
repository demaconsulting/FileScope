package FileScope_FileAccessCommandLine {
    private import FileScope_Scope::Scope;
    private import FileScope_ScopeOptions::ScopeOptions;
    private import FileScope_PathErrors::PathErrors;
    private import FileScope_FsPath::FsPath;
    private import SoftwareItemMetadata::*;

    part def FileAccessCommandLine {
        doc /* Parses and validates the shared --file-access and --allow-root options (values, defaults, conflicts, legacy values refused with the replacement named, help lines, and messages) and creates the content scope of a tool run: the trusted scope for follow, otherwise a contained scope over the given roots or over the working directory and the folders of the source files, never accepting reduced guarantees or hard links. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Policy/FileAccessCommandLine.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Policy/FileAccessCommandLineTests.cs");
            designFiles = ("docs/design/file-scope/policy/file-access-command-line.md");
            verificationFiles = ("docs/verification/file-scope/policy/file-access-command-line.md");
            requirementFiles = ("docs/reqstream/file-scope/policy/file-access-command-line.yaml");
        }
    }

    // Collaborators that the decision or entry point delegates to.
    dependency FileAccessCommandLine to Scope;
    dependency FileAccessCommandLine to ScopeOptions;
    dependency FileAccessCommandLine to PathErrors;
    // FsPath finds the lexical folder of a source file, which only proposes a default root; Scope decides whether it is one.
    dependency FileAccessCommandLine to FsPath;
}
