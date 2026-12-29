namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of nested roots: a root inside another root of the same scope is opened through the outer root under
///     the scope's link mode, so a link planted inside the outer root cannot redirect it. Through the public API only,
///     with a junction on Windows and a symbolic link elsewhere.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates the reproduction of the nested-root hole: with 'root/vendor' a link to the outside folder, a root named
    ///     through it ('root/vendor/styles') is refused when the scope is created, in both contained modes and in both root
    ///     orders, so the secret behind the link is never readable; the error names the root and the fix.
    /// </summary>
    [Fact]
    public void FileScope_Contained_NestedRootThroughLink_CreationRefused()
    {
        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            foreach (var innerFirst in new[] { false, true })
            {
                // Arrange: root/vendor is a link to outside, which holds styles/secret.txt
                using var tree = new TestTree();
                tree.FolderLink("vendor", tree.Outside);
                Directory.CreateDirectory(tree.O("styles"));
                File.WriteAllText(tree.O("styles/secret.txt"), TestTree.Secret);
                var inner = tree.R("vendor/styles");
                var roots = innerFirst ? new[] { inner, tree.Root } : [tree.Root, inner];

                // Act
                var error = Assert.Throws<PathAccessException>(() => Scope.Contained(tree.Base, roots, mode));

                // Assert: the link is named at Block; the root and the fix are named in both modes
                Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, error.Fault);
                Assert.Equal(inner, error.Input);
                Assert.Equal(mode == LinkMode.Block ? tree.R("vendor") : null, error.LinkPath);
                Assert.Contains(inner, error.Message);
                Assert.Contains("name the root by its real path", error.Message);
                Assert.True(mode == LinkMode.Within || error.Message.Contains($"'{tree.R("vendor")}'", StringComparison.Ordinal));
            }
        }
    }

    /// <summary>
    ///     Validates that a nested root reached without any link is opened through the outer root and works as before: its
    ///     files are read, listed, and globbed in both contained modes and both root orders, and the scope reports the
    ///     roots in the order given.
    /// </summary>
    [Fact]
    public void FileScope_Contained_NestedRootWithoutLinks_ReadsListsAndGlobs()
    {
        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            foreach (var innerFirst in new[] { false, true })
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("sub/inner/f.txt", "NESTED");
                tree.Write("top.txt", "TOP");
                var inner = tree.R("sub/inner");
                var roots = innerFirst ? new[] { inner, tree.Root } : [tree.Root, inner];
                using var scope = Scope.Contained(tree.Root, roots, mode);

                // Act
                var nested = scope.ReadAllText(inner + Path.DirectorySeparatorChar + "f.txt");
                var top = scope.ReadAllText(tree.R("top.txt"));
                var listing = scope.List(inner);
                var glob = scope.Glob(PatternList.Of("**/f.txt"));

                // Assert
                Assert.Equal("NESTED", nested);
                Assert.Equal("TOP", top);
                Assert.Equal(["f.txt"], listing.Select(entry => entry.Name));
                Assert.Equal(["sub/inner/f.txt"], glob.Matches.Select(match => match.RelativePath));
                Assert.Equal(roots, scope.Roots);
            }
        }
    }

    /// <summary>
    ///     Validates that a file root nested in another root has the same protection: a file named through a link inside
    ///     the outer root is refused when the scope is created, in both modes and both orders, while a file root reached
    ///     without a link is read.
    /// </summary>
    [Fact]
    public void FileScope_Contained_NestedFileRoot_ThroughLinkRefusedWithoutLinkRead()
    {
        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            foreach (var fileFirst in new[] { false, true })
            {
                // Arrange: root/vendor links to outside, which holds secret.txt; root/sub/a.txt is a plain file
                using var tree = new TestTree();
                tree.FolderLink("vendor", tree.Outside);
                tree.Write("sub/a.txt", "FILE");
                var viaLink = tree.R("vendor/secret.txt");
                var plain = tree.R("sub/a.txt");

                // Act
                var refused = Assert.Throws<PathAccessException>(
                    () => Scope.Contained(tree.Base, fileFirst ? new[] { viaLink, tree.Root } : [tree.Root, viaLink], mode));
                using var scope = Scope.Contained(tree.Base, fileFirst ? new[] { plain, tree.Root } : [tree.Root, plain], mode);

                // Assert
                Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, refused.Fault);
                Assert.Equal(viaLink, refused.Input);
                Assert.Equal("FILE", scope.ReadAllText(plain));
            }
        }
    }

    /// <summary>
    ///     Validates that a nested root whose way from the outer root uses a link that stays under the outer root is
    ///     opened by the within mode, which follows such a link, and refused by the block mode, which refuses every link.
    /// </summary>
    [Fact]
    public void FileScope_Contained_NestedRootThroughLinkInsideOuter_WithinOpensBlockRefuses()
    {
        // Arrange: root/alias is a link to root/real, which holds inner/f.txt
        using var tree = new TestTree();
        tree.Write("real/inner/f.txt", "NESTED");
        tree.FolderLink("alias", tree.R("real"));
        var inner = tree.R("alias/inner");

        // Act
        using var within = Scope.Contained(tree.Base, [tree.Root, inner], LinkMode.Within);
        var block = Assert.Throws<PathAccessException>(() => Scope.Contained(tree.Base, [tree.Root, inner], LinkMode.Block));

        // Assert
        Assert.Equal("NESTED", within.ReadAllText(inner + Path.DirectorySeparatorChar + "f.txt"));
        Assert.Equal(PathFault.LinkRefused, block.Fault);
        Assert.Equal(tree.R("alias"), block.LinkPath);
    }
}
