package FileScope_VariableExpander {
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def VariableExpander {
        doc /* Expands ${NAME} references with the $${ escape, refusing undefined or empty variables. (Planned; documented in the Paths subsystem design until it is implemented.) */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/file-scope/paths.md");
            verificationFiles = ("docs/verification/file-scope/paths.md");
            requirementFiles = ("docs/reqstream/file-scope/paths.yaml");
        }
    }

    // Lexical helpers and the primitive layer it builds on.
    dependency VariableExpander to PathErrors;
}
