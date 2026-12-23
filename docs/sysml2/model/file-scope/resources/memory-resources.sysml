package FileScope_MemoryResources {
    private import FileScope_ContentLocation::ContentLocation;
    private import FileScope_Resource::Resource;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def MemoryResources {
        doc /* An in-memory resolver: named byte content at logical locations with no file system, with add, remove, and hide (an unsaved delete), an optional case-insensitive comparison, copied content, and thread-safe use. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Resources/MemoryResources.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Resources/MemoryResourcesTests.cs");
            designFiles = ("docs/design/file-scope/resources/memory-resources.md");
            verificationFiles = ("docs/verification/file-scope/resources/memory-resources.md");
            requirementFiles = ("docs/reqstream/file-scope/resources/memory-resources.yaml");
        }
    }

    // Collaborators: the location rules, the resource it returns, and the shared faults.
    dependency MemoryResources to ContentLocation;
    dependency MemoryResources to Resource;
    dependency MemoryResources to PathErrors;
}
