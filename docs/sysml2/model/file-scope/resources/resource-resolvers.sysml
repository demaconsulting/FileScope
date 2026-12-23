package FileScope_ResourceResolvers {
    private import FileScope_ContentLocation::ContentLocation;
    private import FileScope_Resource::Resource;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def ResourceResolvers {
        doc /* The resolver contract (IResourceResolver) and what composes it: the convenience forms (miss test, root-referrer open, bounded read, throwing open) and the decorators (overlay, limits, filter, search folders, cancellation), the recording resolver, and the limit, info, and access records. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Resources/IResourceResolver.cs", "src/DemaConsulting.FileScope/Resources/ResourceResolverExtensions.cs", "src/DemaConsulting.FileScope/Resources/ResourceDecorators.cs", "src/DemaConsulting.FileScope/Resources/RecordingResources.cs", "src/DemaConsulting.FileScope/Resources/ResourceRecords.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Resources/ResourceResolverExtensionsTests.cs");
            designFiles = ("docs/design/file-scope/resources/resource-resolvers.md");
            verificationFiles = ("docs/verification/file-scope/resources/resource-resolvers.md");
            requirementFiles = ("docs/reqstream/file-scope/resources/resource-resolvers.yaml");
        }
    }

    // Collaborators: the resource every resolver returns, the location of the referrer, and the shared faults.
    dependency ResourceResolvers to Resource;
    dependency ResourceResolvers to ContentLocation;
    dependency ResourceResolvers to PathErrors;
}
