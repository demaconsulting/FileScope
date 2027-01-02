using System.Text;

namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of FileScope's resource resolution: reading referenced content from a scope, from memory, and from an
///     overlay of memory over a scope, through the public API only, as the user guide shows it.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates reading content that a document references from a scope: the reference resolves against the logical
    ///     location of the referring document, and the scope's containment applies to it.
    /// </summary>
    [Fact]
    public void FileScope_ReadReferencedContent_FromScope_ResolvedAgainstTheDocumentAndContained()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/img/logo.txt", "logo");
        tree.Write("docs/doc.md", "![logo](img/logo.txt)");
        using var scope = Scope.Contained(tree.Root, ["docs"], LinkMode.Within);
        IResourceResolver files = scope;
        var document = ContentLocation.Parse("docs/doc.md");

        // Act
        using var logo = files.Open("img/logo.txt", document);
        var outside = files.TryOpen("../../outside/f.txt", document, out _, out var outsideDecision);
        var remote = files.TryOpen("https://example.com/logo.png", document, out _, out var remoteDecision);

        // Assert
        Assert.Equal("docs/img/logo.txt", logo.Location.Path);
        using (var reader = new StreamReader(logo.Stream))
        {
            Assert.Equal("logo", reader.ReadToEnd());
        }

        Assert.False(outside);
        Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
        Assert.False(remote);
        Assert.Equal(PathFault.RemoteRefused, remoteDecision.Fault);
    }

    /// <summary>
    ///     Validates reading referenced content from memory: a document that exists only as a string has a location, and
    ///     the content it references resolves against it with no file system and no working directory.
    /// </summary>
    [Fact]
    public void FileScope_ReadReferencedContent_FromMemory_NoFileSystemNeeded()
    {
        // Arrange
        var workingDirectory = Environment.CurrentDirectory;
        var memory = new MemoryResources()
            .Add("docs/doc.md", "![chart](charts/c.txt)")
            .Add("docs/charts/c.txt", "chart-data");
        var document = ContentLocation.Parse("docs/doc.md");

        // Act
        var read = memory.TryReadAllBytes("charts/c.txt", document, 1024, out var bytes, out _);
        var escape = memory.TryOpen("../../c.txt", document, out _, out var escapeDecision);

        // Assert
        Assert.True(read);
        Assert.Equal("chart-data", Encoding.UTF8.GetString(bytes!));
        Assert.False(escape);
        Assert.Equal(PathFault.Escapes, escapeDecision.Fault);
        Assert.Equal(workingDirectory, Environment.CurrentDirectory);
    }

    /// <summary>
    ///     Validates an overlay of memory over a scope: unsaved content wins over the saved file, files that exist only on
    ///     disk are still reached, a hidden file reads as missing, and the scope's containment still applies.
    /// </summary>
    [Fact]
    public void FileScope_ReadReferencedContent_MemoryOverScope_UnsavedWinsAndContainmentHolds()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/data.csv", "saved");
        tree.Write("docs/only-disk.csv", "disk");
        using var scope = Scope.Contained(tree.Root, ["docs"], LinkMode.Within);
        var unsaved = new MemoryResources().Add("docs/data.csv", "unsaved");
        var resources = unsaved.Overlay(scope).WithLimits(new ResourceLimits(MaxBytes: 1024, MaxCount: 10));
        var document = ContentLocation.Parse("docs/doc.md");

        // Act
        var data = resources.TryReadAllBytes("data.csv", document, 1024, out var dataBytes, out _);
        var disk = resources.TryReadAllBytes("only-disk.csv", document, 1024, out var diskBytes, out _);
        unsaved.Hide("docs/only-disk.csv");
        var hidden = resources.TryOpen("only-disk.csv", document, out _, out var hiddenDecision);
        var outside = resources.TryOpen("../../outside/f.txt", document, out _, out var outsideDecision);

        // Assert
        Assert.True(data && disk);
        Assert.Equal("unsaved", Encoding.UTF8.GetString(dataBytes!));
        Assert.Equal("disk", Encoding.UTF8.GetString(diskBytes!));
        Assert.False(hidden);
        Assert.Equal(PathFault.NotFound, hiddenDecision.Fault);
        Assert.False(outside);
        Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
    }

    /// <summary>
    ///     Validates reading through a scope whose base folder is on another volume than its files (a second drive on
    ///     Windows, a second mount on Linux), with the public API only: a rooted reference is read in the follow mode,
    ///     and in the contained modes only under a root, the same as <see cref="Scope.TryOpenRead"/> reads the path, and
    ///     never refused as unsupported. Skipped, with the reason, where the machine has no second volume.
    /// </summary>
    [Fact]
    public void FileScope_ReadReferencedContent_FromScopeOnAnotherVolume_ReadsAsAPathDoes()
    {
        // Arrange: the files are named by rooted paths, and the base folder of every scope is on the other volume
        CrossVolume.Require();
        using var tree = new TestTree();
        tree.Write("docs/build.log", "the log");
        var baseFolder = CrossVolume.CreateBaseFolder();
        try
        {
            var inside = tree.R("docs/build.log");
            var outside = tree.O("f.txt");
            using var trusted = Scope.Trusted(baseFolder);
            using var within = Scope.Contained(baseFolder, [tree.Root], LinkMode.Within);
            using var block = Scope.Contained(baseFolder, [tree.Root], LinkMode.Block);

            // Act
            var outcomes = new[] { trusted, within, block }
                .SelectMany(scope => new[] { inside, outside }.Select(path => (Resolver: scope.ResolverOutcome(path), Path: scope.StreamOutcome(path))))
                .ToList();

            // Assert: follow reads both; a contained scope reads the file under the root and refuses the other
            Assert.All(outcomes, o => Assert.Equal(o.Path, o.Resolver));
            Assert.Equal(
                ["read:the log", "read:" + TestTree.Secret, "read:the log", "refused:OutsideRoots", "read:the log", "refused:OutsideRoots"],
                outcomes.Select(o => o.Resolver));
        }
        finally
        {
            Directory.Delete(baseFolder, recursive: true);
        }
    }
}
