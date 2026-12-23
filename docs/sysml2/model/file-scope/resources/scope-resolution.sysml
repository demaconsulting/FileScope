package FileScope_ScopeResolution {
    private import FileScope_ReferenceSyntax::ReferenceSyntax;
    private import FileScope_ContentLocation::ContentLocation;
    private import FileScope_Resource::Resource;
    private import FileScope_Scope::Scope;
    private import FileScope_PathErrors::PathErrors;
    private import SoftwareItemMetadata::*;

    part def ScopeResolution {
        doc /* The resolution of a reference through a scope (Scope.TryOpen): classifies the reference, resolves a relative one against the folder of the referrer, and opens it through the scope's own handle-based read, so every decision of the scope applies. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Resources/ScopeResolution.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Resources/ScopeResolutionTests.cs");
            designFiles = ("docs/design/file-scope/resources/scope-resolution.md");
            verificationFiles = ("docs/verification/file-scope/resources/scope-resolution.md");
            requirementFiles = ("docs/reqstream/file-scope/resources/scope-resolution.yaml");
        }
    }

    // Collaborators: the classifier and location rules, the resource it returns, and the scope that decides.
    dependency ScopeResolution to ReferenceSyntax;
    dependency ScopeResolution to ContentLocation;
    dependency ScopeResolution to Resource;
    dependency ScopeResolution to Scope;
    dependency ScopeResolution to PathErrors;
}
