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
    ///     Validates that a file root whose name is given to another regular file after the scope was created reads what
    ///     now has the name, exactly as a folder root does (the grant is the name, with no identity pin).
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_ReplacedAfterCreation_ReadsWhatHasTheName()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("README.md", "ROOT-FILE");
            using var scope = Scope.Contained(tree.Root, ["README.md"], mode);
            using var folder = Scope.Contained(tree.Root, [tree.Root], mode);
            File.Delete(tree.R("README.md"));
            File.WriteAllText(tree.R("README.md"), "NEW-FILE");

            // Act
            var text = scope.ReadAllText("README.md");

            // Assert
            Assert.Equal("NEW-FILE", text);
            Assert.Equal(folder.ReadAllText("README.md"), text);
        }
    }

    /// <summary>
    ///     Validates that a file root with several hard links is refused with HardLinkRefused unless hard links are
    ///     allowed, in both contained modes, exactly as a file in a folder root, and that another name of the same file
    ///     is outside the roots.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_HardLinkedRoot_RefusedUnlessAllowed()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("README.md", "ROOT-FILE");
            tree.HardLink("copy.md", tree.R("README.md"));
            using var refusing = tree.OpenScopeRoots(mode, ["README.md"]);
            using var allowing = tree.OpenScopeRoots(mode, ["README.md"], allowHardLinks: true);

            // Act
            var refused = refusing.TryReadAllText("README.md", out _, out var refusedDecision);
            var info = refusing.TryGetInfo("README.md", out _, out var infoDecision);
            var text = allowing.ReadAllText("README.md");
            var other = allowing.TryReadAllText("copy.md", out _, out var otherDecision);

            // Assert
            Assert.False(refused);
            Assert.Equal(PathFault.HardLinkRefused, refusedDecision.Fault);
            Assert.False(info);
            Assert.Equal(PathFault.HardLinkRefused, infoDecision.Fault);
            Assert.Equal("ROOT-FILE", text);
            Assert.False(other);
            Assert.Equal(PathFault.OutsideRoots, otherDecision.Fault);
        }
    }

    /// <summary>
    ///     Validates that a file root written as a symbolic link follows the link mode like a link inside a folder root: the
    ///     block mode refuses it, and the within mode reads it only when it resolves to a file inside an allowed root.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_LinkedRoot_FollowsLinkMode()
    {
        // Arrange: alias.txt -> sub/real.txt (inside the folder root 'sub'), outside.txt -> an outside file
        using var tree = new TestTree();
        tree.Write("sub/real.txt", "REAL");
        tree.SymbolicLink("alias.txt", tree.R("sub/real.txt"));
        tree.SymbolicLink("outside.txt", tree.O("secret.txt"));
        using var block = Scope.Contained(tree.Root, ["alias.txt", "sub"], LinkMode.Block);
        using var within = Scope.Contained(tree.Root, ["alias.txt", "outside.txt", "sub"], LinkMode.Within);

        // Act
        var blocked = block.TryReadAllText("alias.txt", out _, out var blockedDecision);
        var inside = within.ReadAllText("alias.txt");
        var outside = within.TryReadAllText("outside.txt", out var outsideText, out var outsideDecision);

        // Assert
        Assert.False(blocked);
        Assert.Equal(PathFault.LinkRefused, blockedDecision.Fault);
        Assert.Equal("REAL", inside);
        Assert.False(outside);
        Assert.Null(outsideText);
        Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
    }

    /// <summary>
    ///     Validates the invariant that a file root behaves exactly like a folder root that contains only that file: for
    ///     every link mode, with and without hard links allowed, and for every way the file can be named or changed (the
    ///     file, a case variant, a path with a '..' segment, a trailing separator, removed, replaced by another file,
    ///     hard-linked, and where links can be created, replaced by a link to an allowed root or to the outside), reading
    ///     it through a file root gives the same outcome as reading it through the folder that holds it.
    /// </summary>
    [Fact]
    public void FileScope_Contained_FileRoot_BehavesLikeFolderRootWithOnlyThatFile()
    {
        var links = Capability.CanCreateLink(LinkKind.SymbolicLinkFile) ||
                    Environment.GetEnvironmentVariable("FILESCOPE_REQUIRE_LINKS") == "1";
        var scenarios = new List<(string Name, Action<TestTree> Change)>
        {
            ("intact", _ => { }),
            ("removed", tree => File.Delete(tree.R("holder/README.md"))),
            ("replaced", tree =>
            {
                File.Delete(tree.R("holder/README.md"));
                File.WriteAllText(tree.R("holder/README.md"), "NEW-FILE");
            }),
            ("hard-linked", tree => tree.HardLink("holder/copy.md", tree.R("holder/README.md"))),
        };
        if (links)
        {
            scenarios.Add(("link-to-allowed-root", tree =>
            {
                File.Delete(tree.R("holder/README.md"));
                tree.SymbolicLink("holder/README.md", tree.R("sub/real.txt"));
            }
            ));
            scenarios.Add(("link-to-outside", tree =>
            {
                File.Delete(tree.R("holder/README.md"));
                tree.SymbolicLink("holder/README.md", tree.O("secret.txt"));
            }
            ));
        }

        foreach (var (scenario, change) in scenarios)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                foreach (var allowHardLinks in new[] { false, true })
                {
                    // Arrange: one file in a folder, granted once as a file root and once as a folder root
                    using var tree = new TestTree();
                    tree.Write("holder/README.md", "ROOT-FILE");
                    tree.Write("sub/real.txt", "REAL");
                    using var fileRoot = tree.OpenScopeRoots(mode, ["holder/README.md", "sub"], allowHardLinks: allowHardLinks);
                    using var folderRoot = tree.OpenScopeRoots(mode, ["holder", "sub"], allowHardLinks: allowHardLinks);
                    var forms = new List<string> { "holder/README.md", "holder/sub/../README.md", "./holder/./README.md", "holder/README.md/" };
                    if (tree.IgnoresCase())
                    {
                        forms.Add("holder/readme.md");
                    }

                    // Act
                    change(tree);

                    // Assert
                    foreach (var form in forms)
                    {
                        Assert.True(
                            Outcome(folderRoot, form) == Outcome(fileRoot, form),
                            $"{scenario}/{mode}/hard links {allowHardLinks} '{form}': file root {Outcome(fileRoot, form)}, folder root {Outcome(folderRoot, form)}");
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Reads a file and describes the outcome: its text, or the fault of the refusal.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="path">The path.</param>
    /// <returns>The outcome.</returns>
    private static string Outcome(Scope scope, string path) =>
        scope.TryReadAllText(path, out var text, out var decision) ? $"read:{text}" : $"refused:{decision.Fault}";
}
