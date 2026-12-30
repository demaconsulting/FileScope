namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of the shared file-access command line: one parser for <c>--file-access</c> and <c>--allow-root</c>
///     that gives a tool the content scope of its run, through the public API only, with a junction on Windows and a
///     symbolic link elsewhere.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates that a tool that passes its document to the helper gets a scope that confines the files the document
    ///     names: the folders of the working directory and of the document are readable, a reference that leaves them is
    ///     refused, a link is refused at block, and the follow mode keeps today's behavior.
    /// </summary>
    [Fact]
    public void FileScope_FileAccessOptions_CommandLineToContentScope_ConfinesDocumentNamedFiles()
    {
        // Arrange: the document sits in docs; escape is a link to the outside folder
        using var tree = new TestTree();
        tree.Write("docs/doc.md", "DOC");
        tree.Write("docs/pic.txt", "PIC");
        tree.FolderLink("escape", tree.Outside);
        var block = new FileAccessCommandLine();
        block.Accept("--file-access", "block");
        var follow = new FileAccessCommandLine();

        // Act
        using var scope = block.CreateContentScope(tree.Root, ["docs/doc.md"]);
        using var trusted = follow.CreateContentScope(tree.Root, ["docs/doc.md"]);
        var picture = scope.ReadAllText("docs/pic.txt");
        var reference = scope.Check("docs/../../outside/f.txt", ScopeAccess.Read);
        var link = Assert.Throws<PathAccessException>(() => scope.ReadAllText("escape/f.txt"));

        // Assert
        Assert.Equal("PIC", picture);
        Assert.Equal(PathFault.OutsideRoots, reference.Fault);
        Assert.Equal(PathFault.LinkRefused, link.Fault);
        Assert.Equal(TestTree.Secret, trusted.ReadAllText("escape/f.txt"));
    }

    /// <summary>
    ///     Validates that every mistake is refused with the shared message when the options are parsed or the scope is
    ///     created, before any input is read: an invalid value, a legacy value with its replacement, a missing value, roots
    ///     with follow, and a root that does not exist.
    /// </summary>
    [Fact]
    public void FileScope_FileAccessOptions_MistakesRefusedBeforeAnyInputRead()
    {
        // Arrange
        using var tree = new TestTree();
        var messages = new List<string>();

        // Act: each mistake is made by a tool run of its own
        foreach (var args in new[]
        {
            new[] { "--file-access", "everything" },
            ["--file-access", "any"],
            ["--file-access", "no-symlinks"],
            ["--file-access", "roots,no-symlinks"],
            ["--allow-root"],
            ["--file-access"],
            ["--allow-root", "build/out"],
            ["--file-access", "follow", "--allow-root", "build/out"],
        })
        {
            var access = new FileAccessCommandLine();
            var error = Assert.ThrowsAny<ArgumentException>(() =>
            {
                for (var i = 0; i < args.Length;)
                {
                    i = access.Consume(args, i);
                }

                access.CreateContentScope(tree.Base, ["input.md"]).Dispose();
            });
            messages.Add(error.Message);
        }

        // Assert
        Assert.Equal(
            [
                "Option value 'everything' is not valid; --file-access takes follow, within, or block.",
                "Option value 'any' is not valid; --file-access takes follow, within, or block: write follow instead of any.",
                "Option value 'no-symlinks' is not valid; --file-access takes follow, within, or block: write block instead of no-symlinks (block also keeps files inside the allowed roots).",
                "Option value 'roots,no-symlinks' is not valid; --file-access takes follow, within, or block: write block instead of roots,no-symlinks.",
                "Option value '--allow-root' is not valid; it needs a folder or file.",
                "Option value '--file-access' is not valid; it needs a mode: follow, within, or block.",
                "Path 'build/out' does not exist; pass an existing regular file or folder as a root.",
                "Option value '--allow-root' is not valid; it cannot be used with --file-access follow.",
            ],
            messages);
    }

    /// <summary>
    ///     Validates that a file with more than one hard link, which can name a file outside every root, is refused by the
    ///     content scope in both contained modes and that no option of the contract allows it.
    /// </summary>
    [Fact]
    public void FileScope_FileAccessOptions_HardLinkedContentFile_RefusedWithoutSwitch()
    {
        foreach (var mode in new[] { "within", "block" })
        {
            // Arrange: root/inner.txt is a second name of the outside secret
            using var tree = new TestTree();
            tree.HardLink("inner.txt", tree.O("secret.txt"));
            var access = new FileAccessCommandLine();
            access.Accept("--file-access", mode);

            // Act
            using var scope = access.CreateContentScope(tree.Root, []);
            var error = Assert.Throws<PathAccessException>(() => scope.ReadAllText("inner.txt"));

            // Assert
            Assert.Equal(PathFault.HardLinkRefused, error.Fault);
            Assert.DoesNotContain(TestTree.Secret, error.Message);
        }
    }
}
