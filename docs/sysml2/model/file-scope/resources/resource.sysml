package FileScope_Resource {
    private import FileScope_ContentLocation::ContentLocation;
    private import SoftwareItemMetadata::*;

    part def Resource {
        doc /* An opened resource: the readable stream it owns, the location where it was found, an identity for cycle detection, the length when known, the reduced-guarantee marker, and the owner of the handle behind the stream. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.FileScope/Resources/Resource.cs");
            testFiles = ("test/DemaConsulting.FileScope.Tests/Resources/ResourceTests.cs");
            designFiles = ("docs/design/file-scope/resources/resource.md");
            verificationFiles = ("docs/verification/file-scope/resources/resource.md");
            requirementFiles = ("docs/reqstream/file-scope/resources/resource.yaml");
        }
    }

    // The location is where the resource was found.
    dependency Resource to ContentLocation;
}
