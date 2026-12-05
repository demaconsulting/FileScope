namespace DemaConsulting.FileScope.Tests.Primitives;

/// <summary>
///     Unit tests of the PosixPrimitives unit through the platform implementation (Linux and macOS only).
/// </summary>
public class PosixPrimitivesTests
{
    /// <summary>
    ///     Validates that a final symbolic link is reported as a link for every intent, including the folder intent
    ///     where Linux reports ENOTDIR before ELOOP.
    /// </summary>
    [Fact]
    public void PosixPrimitives_OpenChild_SymbolicLink_ReportsLinkForEveryIntent()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: a link to a file and a link to a folder
        using var tree = new TestTree();
        tree.SymbolicLink("file-link", tree.O("secret.txt"));
        tree.SymbolicLink("folder-link", tree.Outside, folder: true);
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var statuses = new[] { "file-link", "folder-link" }
            .SelectMany(name => new[] { OpenIntent.ReadFile, OpenIntent.ReadFolder, OpenIntent.Facts }
                .Select(intent => primitives.OpenChild(root, name, intent).Status))
            .ToList();

        // Assert
        Assert.All(statuses, status => Assert.Equal(ChildStatus.Link, status));
    }

    /// <summary>
    ///     Validates that a file opened with the folder intent is reported as not a folder, and a missing name as
    ///     not found.
    /// </summary>
    [Fact]
    public void PosixPrimitives_OpenChild_FileForFolderAndMissing_Reported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act / Assert
        Assert.Equal(ChildStatus.NotDirectory, primitives.OpenChild(root, "f.txt", OpenIntent.ReadFolder).Status);
        Assert.Equal(ChildStatus.NotFound, primitives.OpenChild(root, "missing", OpenIntent.ReadFile).Status);
    }

    /// <summary>
    ///     Validates that a link's target text is read relative to the folder, and a non-link reads as null.
    /// </summary>
    [Fact]
    public void PosixPrimitives_ReadLink_RelativeTarget_ReturnsText()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.SymbolicLink("rel", "../outside/secret.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act / Assert
        Assert.Equal("../outside/secret.txt", primitives.ReadLink(root, "rel"));
        Assert.Null(primitives.ReadLink(root, "f.txt"));
    }

    /// <summary>
    ///     Validates the facts of a named pipe (opened without blocking) and of a hard-linked file.
    /// </summary>
    [Fact]
    public void PosixPrimitives_GetInfo_PipeAndHardLink_ReportKindAndCount()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        LinkFactory.CreateNamedPipe(tree.R("pipe"));
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        using var pipe = primitives.OpenChild(root, "pipe", OpenIntent.Facts).Handle!;
        using var hardLink = primitives.OpenChild(root, "hl.txt", OpenIntent.ReadFile).Handle!;

        // Act / Assert
        Assert.Equal(EntryKind.Other, primitives.GetInfo(pipe).Kind);
        Assert.Equal(2, primitives.GetInfo(hardLink).LinkCount);
        Assert.False(primitives.GetInfo(hardLink).IsNetwork);
    }

    /// <summary>
    ///     Validates that listing reports files, folders, links, and other entries with their kinds.
    /// </summary>
    [Fact]
    public void PosixPrimitives_ListNames_ReportsKinds()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.Write("d/x.txt");
        tree.SymbolicLink("l", tree.Outside, folder: true);
        LinkFactory.CreateNamedPipe(tree.R("p"));
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var entries = primitives.ListNames(root).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();

        // Assert
        Assert.Equal(
            [
                new DirectoryEntry("d", EntryKind.Folder), new DirectoryEntry("f.txt", EntryKind.File),
                new DirectoryEntry("l", EntryKind.Link), new DirectoryEntry("p", EntryKind.Other),
            ],
            entries);
    }
}
