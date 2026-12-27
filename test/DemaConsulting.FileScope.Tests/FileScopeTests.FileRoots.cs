namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of FileScope's file roots: a contained scope whose root is one existing regular file, through the
///     public API only, as the user guide shows it.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates that a contained scope over one file root reads exactly that file, in the within and block modes, and
    ///     lists the file's real path as its root.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_ReadsOnlyThatFile()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("README.md", "ROOT-FILE");
            tree.Write("other.txt", "CANARY");
            using var scope = Scope.Contained(tree.Root, [tree.R("README.md")], mode);

            // Act
            var text = scope.ReadAllText("README.md");
            using var file = scope.OpenRead("README.md");
            var info = scope.GetInfo("README.md");

            // Assert
            Assert.Equal("ROOT-FILE", text);
            Assert.Equal(9, file.Length);
            Assert.Equal(EntryKind.File, info.Kind);
            Assert.Equal([tree.R("README.md")], scope.Roots);
            Assert.True(scope.FileExists("README.md"));
        }
    }

    /// <summary>
    ///     Validates that a contained scope over one file root refuses a sibling, a name that starts with the file's name,
    ///     the folder that holds the file, the folder above it, and traversal out of it, without reading anything, and that
    ///     the folder cannot be listed or globbed through the file.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_SiblingsParentAndPrefixRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        tree.Write("README.md.bak", "CANARY");
        tree.Write("README.mdx", "CANARY");
        tree.Write("other.txt", "CANARY");
        using var scope = Scope.Contained(tree.Root, ["README.md"]);

        // Act
        var refused = new[] { "other.txt", "README.md.bak", "README.mdx", ".", "..", "README.md/..", "../outside/f.txt", "README.md/child" }
            .Select(path => (Path: path, Read: scope.TryReadAllText(path, out _, out var decision), decision.Fault))
            .ToList();
        var listed = scope.TryList(".", out _, out var listDecision);
        var glob = scope.Glob(PatternList.Of("*.md"));

        // Assert
        Assert.All(refused, r => Assert.True(!r.Read && r.Fault == PathFault.OutsideRoots, $"'{r.Path}': {r.Fault}"));
        Assert.False(listed);
        Assert.Equal(PathFault.OutsideRoots, listDecision.Fault);
        Assert.Empty(glob.Matches);
        Assert.Equal(tree.R("README.md"), Assert.Single(scope.Glob(PatternList.Of("README.md")).Matches).FullPath);
    }

    /// <summary>
    ///     Validates that a file root is read-only: every write, creation, and deletion of the file is refused with Denied,
    ///     the no-I/O check agrees, and nothing in the file's folder changes.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_WritesDenied()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        using var scope = Scope.Contained(tree.Root, ["README.md"]);
        var before = Directory.GetFileSystemEntries(tree.Root).Order().ToList();

        // Act
        var write = scope.TryWriteAllText("README.md", "X", out var writeDecision);
        var create = scope.TryCreateNew("README.md", out var stream, out var createDecision);
        stream?.Dispose();
        var delete = scope.TryDelete("README.md", out var deleteDecision);
        var sibling = scope.TryWriteAllText("new.txt", "X", out var siblingDecision);

        // Assert
        Assert.False(write || create || delete || sibling);
        Assert.Equal(PathFault.Denied, writeDecision.Fault);
        Assert.Equal(PathFault.Denied, createDecision.Fault);
        Assert.Equal(PathFault.Denied, deleteDecision.Fault);
        Assert.Equal(PathFault.OutsideRoots, siblingDecision.Fault);
        Assert.Equal(PathFault.Denied, scope.Check("README.md", ScopeAccess.Write).Fault);
        Assert.Equal("ROOT-FILE", File.ReadAllText(tree.R("README.md")));
        Assert.Equal(before, Directory.GetFileSystemEntries(tree.Root).Order().ToList());
    }

    /// <summary>
    ///     Validates that a file root whose name is given to another file after the scope was created never reads the
    ///     replacement: the read is refused as changed.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_ReplacedAfterCreation_NeverReadsReplacement()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("README.md", "ROOT-FILE");
            using var scope = Scope.Contained(tree.Root, ["README.md"], mode);
            File.Delete(tree.R("README.md"));
            File.WriteAllText(tree.R("README.md"), TestTree.Secret);

            // Act
            var read = scope.TryReadAllText("README.md", out var text, out var decision);

            // Assert
            Assert.False(read);
            Assert.Null(text);
            Assert.Equal(PathFault.Changed, decision.Fault);
        }
    }

    /// <summary>
    ///     Validates that a file root with several hard links is readable at its own name without the hard-link option,
    ///     while another name of the same file is outside the roots.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_HardLinkedRoot_Readable()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        tree.HardLink("copy.md", tree.R("README.md"));
        using var scope = Scope.Contained(tree.Root, ["README.md"]);

        // Act
        var text = scope.ReadAllText("README.md");
        var other = scope.TryReadAllText("copy.md", out _, out var otherDecision);

        // Assert
        Assert.Equal("ROOT-FILE", text);
        Assert.False(other);
        Assert.Equal(PathFault.OutsideRoots, otherDecision.Fault);
    }
}
