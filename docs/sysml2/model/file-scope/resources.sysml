package FileScope_ResourcesSubsystem {
    public import FileScope_ReferenceSyntax::*;
    public import FileScope_ContentLocation::*;
    public import FileScope_Resource::*;
    public import FileScope_MemoryResources::*;
    public import FileScope_ResourceResolvers::*;
    public import FileScope_ScopeResolution::*;
    private import FileScope_Interfaces::*;
    private import SoftwareItemMetadata::*;

    part def ResourcesSubsystem {
        doc /* Reading what a document refers to: the one classifier of reference text, the logical location of a file, the opened resource, the in-memory resolver, the resolver contract with its decorators (overlay, limits, filter, search folders, cancellation, recording), and the resolution of a reference through a scope. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.FileScope.Tests/Resources/ResourcesSubsystemTests.cs", "test/DemaConsulting.FileScope.Tests/Resources/ResourceRobustnessTests.cs");
            designFiles = ("docs/design/file-scope/resources.md");
            verificationFiles = ("docs/verification/file-scope/resources.md");
            requirementFiles = ("docs/reqstream/file-scope/resources.yaml");
        }

        port api : ResourcesApi;

        part referenceSyntax : ReferenceSyntax;
        part contentLocation : ContentLocation;
        part resource : Resource;
        part memoryResources : MemoryResources;
        part resourceResolvers : ResourceResolvers;
        part scopeResolution : ScopeResolution;
    }
}
