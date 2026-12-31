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

                // Assert: the root, the link on its way (named at Within in the message only), and the fix are named
                Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, error.Fault);
                Assert.Equal(inner, error.Input);
                Assert.Equal(mode == LinkMode.Block ? tree.R("vendor") : null, error.LinkPath);
                Assert.Contains(inner, error.Message);
                Assert.Contains("name the root by its real path", error.Message);
                Assert.Contains($"'{tree.R("vendor")}'", error.Message);
            }
        }
    }

    /// <summary>
    ///     Validates that a scope with more than one root refuses a root whose path cannot be traced: with 'base/hop' a
    ///     link whose target cannot be followed by names (an empty one, as the primitives report a network, device, or
    ///     volume target), creation fails in both contained modes with <c>InvalidOption</c>, naming the root as given and
    ///     telling the host to name a path that can be traced, and no handle is left open; the same root alone, a scope
    ///     of one root, is created and opened as written (its root is captured as the real path of the folder it opened).
    /// </summary>
    [Fact]
    public void FileScope_Contained_RootsBehindUntraceableLink_CreationRefusedWithInvalidOption()
    {
        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            // Arrange: base/hop links to outside, which holds a; the primitives cannot follow hop by names
            using var tree = new TestTree();
            var hop = Path.Join(tree.Base, "hop");
            TestTree.CreateFolderLink(hop, tree.Outside);
            Directory.CreateDirectory(tree.O("a"));
            var root = Path.Join(hop, "a");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
            {
                MapReadLink = (name, target) => name == "hop" ? string.Empty : target,
            };
            var several = new ScopeOptions { BaseDirectory = tree.Base, LinkMode = mode, Roots = [root, tree.Root] };

            // Act
            var error = Record.Exception(() => Scope.Create(several, primitives));
            using var single = Scope.Create(several with { Roots = [root] }, primitives);

            // Assert: refused, naming the root and the fix; the single root is created as written
            var refused = Assert.IsType<PathException>(error);
            Assert.Equal(PathFault.InvalidOption, refused.Fault);
            Assert.Equal(root, refused.Input);
            Assert.Contains(root, refused.Message);
            Assert.Contains("path that can be traced", refused.Message);
            Assert.Equal([tree.O("a")], single.Roots);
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

    /// <summary>
    ///     Validates the reproduction of the nested-root hole that a spelling-based decision left: with 'root/vendor' a
    ///     link to the outside folder, a root that reaches the planted link through another spelling of 'root' (an alias
    ///     link to 'root' that is itself outside it, a link to the planted link, a link into the middle of 'root') is
    ///     nested by the file system and is refused when the scope is created, in both contained modes and both root
    ///     orders, so nothing behind the link is listed or read; the error names the root and the fix, and the link when
    ///     the link is one of the root's own written names.
    /// </summary>
    [Fact]
    public void FileScope_Contained_NestedRootThroughOtherSpellingOfOuter_CreationRefusedBeforeReadOrList()
    {
        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            foreach (var innerFirst in new[] { false, true })
            {
                // Arrange: root/vendor and root/sub/deep link to outside; alias links to root, shortcut to root/vendor,
                // middle to root/sub; each root below names the planted link through a path that is not spelled in root
                using var tree = new TestTree();
                tree.FolderLink("vendor", tree.Outside);
                tree.Folder("sub");
                tree.FolderLink("sub/deep", tree.Outside);
                var alias = Path.Join(tree.Base, "alias");
                TestTree.CreateFolderLink(alias, tree.Root);
                var shortcut = Path.Join(tree.Base, "shortcut");
                TestTree.CreateFolderLinkToLink(shortcut, tree.R("vendor"));
                var middle = Path.Join(tree.Base, "middle");
                TestTree.CreateFolderLink(middle, tree.R("sub"));

                // The link of the root's own text that is named, if any: written names only
                (string Inner, string? Named)[] spellings =
                [
                    (Path.Join(alias, "vendor"), Path.Join(alias, "vendor")),
                    (shortcut, null),
                    (Path.Join(middle, "deep"), Path.Join(middle, "deep")),
                ];

                foreach (var (inner, named) in spellings)
                {
                    // Act: a scope that was created would list and read the secret behind the link
                    var listed = Array.Empty<string>();
                    string? read = null;
                    var error = Record.Exception(() =>
                    {
                        using var scope = Scope.Contained(tree.Base, innerFirst ? [inner, tree.Root] : [tree.Root, inner], mode);
                        listed = scope.List(inner).Select(entry => entry.Name).ToArray();
                        read = scope.ReadAllText(Path.Join(inner, "secret.txt"));
                    });

                    // Assert: nothing was listed or read, and the creation was refused naming the root and the fix
                    Assert.Empty(listed);
                    Assert.Null(read);
                    var refused = Assert.IsType<PathAccessException>(error);
                    Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, refused.Fault);
                    Assert.Equal(inner, refused.Input);
                    Assert.Equal(mode == LinkMode.Block ? named : null, refused.LinkPath);
                    Assert.Contains(inner, refused.Message);
                    Assert.Contains("name the root by its real path", refused.Message);
                }
            }
        }
    }

    /// <summary>
    ///     Validates that the decision does not depend on the case a root is spelled in: the alias of the outer root,
    ///     written in another case where the folder ignores case, is the same folder, so the root behind the planted link
    ///     is refused in both modes and both orders, before anything is read.
    /// </summary>
    [Fact]
    public void FileScope_Contained_NestedRootThroughCaseVariantOfAlias_CreationRefused()
    {
        // Arrange: root/vendor links to outside; alias links to root; the alias is written in capitals
        using var tree = new TestTree();
        Assert.SkipUnless(tree.IgnoresCase(), "the file system distinguishes case, so a case variant is another name");
        tree.FolderLink("vendor", tree.Outside);
        TestTree.CreateFolderLink(Path.Join(tree.Base, "alias"), tree.Root);
        var inner = Path.Join(tree.Base, "ALIAS", "VENDOR");

        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            foreach (var innerFirst in new[] { false, true })
            {
                // Act
                var error = Assert.Throws<PathAccessException>(() =>
                {
                    using var scope = Scope.Contained(tree.Base, innerFirst ? [inner, tree.Root] : [tree.Root, inner], mode);
                });

                // Assert
                Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, error.Fault);
                Assert.Equal(inner, error.Input);
            }
        }
    }

    /// <summary>
    ///     Validates that the decision does not depend on the form a root is written in: the alias of the outer root
    ///     written in the Windows extended form ('\\?\') is the same folder, so the root behind the planted link is
    ///     refused in both modes and both orders, before anything is read. Skipped outside Windows.
    /// </summary>
    [Fact]
    public void FileScope_Contained_NestedRootThroughExtendedFormOfAlias_CreationRefused()
    {
        // Arrange: root/vendor links to outside; alias links to root; the root is written as \\?\...\alias\vendor
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the extended form is a Windows path form");
        using var tree = new TestTree();
        tree.FolderLink("vendor", tree.Outside);
        TestTree.CreateFolderLink(Path.Join(tree.Base, "alias"), tree.Root);
        var inner = @"\\?\" + Path.Join(tree.Base, "alias", "vendor");

        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            foreach (var innerFirst in new[] { false, true })
            {
                // Act
                var error = Assert.Throws<PathAccessException>(() =>
                {
                    using var scope = Scope.Contained(tree.Base, innerFirst ? [inner, tree.Root] : [tree.Root, inner], mode);
                });

                // Assert
                Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, error.Fault);
                Assert.Equal(inner, error.Input);
            }
        }
    }

    /// <summary>
    ///     Validates that the decision does not depend on the kind of link the alias is: a symbolic link to the outer
    ///     root (needs the privilege on Windows, where the test is skipped without it) is the same folder as the outer
    ///     root, so the root behind the planted link is refused in both modes and both orders, before anything is read.
    /// </summary>
    [Fact]
    public void FileScope_Contained_NestedRootThroughSymbolicLinkAlias_CreationRefused()
    {
        // Arrange: root/vendor links to outside; alias is a symbolic link to root
        using var tree = new TestTree();
        Capability.RequireLink(tree.Scratch, LinkKind.SymbolicLinkFolder);
        tree.FolderLink("vendor", tree.Outside);
        var alias = Path.Join(tree.Base, "alias");
        Assert.True(LinkCreator.TryCreate(LinkKind.SymbolicLinkFolder, alias, tree.Root, relativeTarget: false, out var reason), reason);
        var inner = Path.Join(alias, "vendor");

        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            foreach (var innerFirst in new[] { false, true })
            {
                // Act
                var error = Assert.Throws<PathAccessException>(() =>
                {
                    using var scope = Scope.Contained(tree.Base, innerFirst ? [inner, tree.Root] : [tree.Root, inner], mode);
                });

                // Assert
                Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, error.Fault);
                Assert.Equal(inner, error.Input);
                Assert.Equal(mode == LinkMode.Block ? inner : null, error.LinkPath);
            }
        }
    }

    /// <summary>
    ///     Validates that the decision does not depend on a short (8.3) spelling of the outer root: the root behind the
    ///     planted link, written through the short name of the outer folder, is the same folder, so it is refused in both
    ///     modes and both orders (with the short-name fault, the written-path rule), before anything is read. Skipped
    ///     where short names are not a rule or are disabled.
    /// </summary>
    [Fact]
    public void FileScope_Contained_NestedRootThroughShortNameOfOuter_CreationRefused()
    {
        // Arrange: base/long-outer-folder is the outer root and has a short name; its vendor links to outside
        Assert.SkipUnless(OperatingSystem.IsWindows(), "short (8.3) names are a Windows rule");
        using var tree = new TestTree();
        var outer = Path.Join(tree.Base, "long-outer-folder");
        Directory.CreateDirectory(outer);
        TestTree.CreateFolderLink(Path.Join(outer, "vendor"), tree.Outside);
        var shortOuter = Path.Join(tree.Base, "LONG-O~1");
        Assert.SkipUnless(Directory.Exists(shortOuter), "8.3 short names are disabled");
        var inner = Path.Join(shortOuter, "vendor");

        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            foreach (var innerFirst in new[] { false, true })
            {
                // Act
                var error = Assert.Throws<PathException>(() =>
                {
                    using var scope = Scope.Contained(tree.Base, innerFirst ? [inner, outer] : [outer, inner], mode);
                });

                // Assert
                Assert.Equal(PathFault.ShortName, error.Fault);
                Assert.Equal(inner, error.Input);
            }
        }
    }

    /// <summary>
    ///     Validates that a root written through an alias of the outer root, with no link planted inside it, is read,
    ///     listed, and globbed in both contained modes and both orders: the alias is the host's own path, and the folder
    ///     is the outer root's content, so it behaves as any nested root does.
    /// </summary>
    [Fact]
    public void FileScope_Contained_NestedRootThroughAliasOfOuterWithoutLink_ReadsAndLists()
    {
        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            foreach (var innerFirst in new[] { false, true })
            {
                // Arrange: alias links to root, which holds sub/f.txt
                using var tree = new TestTree();
                tree.Write("sub/f.txt", "NESTED");
                var alias = Path.Join(tree.Base, "alias");
                TestTree.CreateFolderLink(alias, tree.Root);
                var inner = Path.Join(alias, "sub");
                var roots = innerFirst ? new[] { inner, tree.Root } : [tree.Root, inner];
                using var scope = Scope.Contained(tree.Base, roots, mode);

                // Act
                var read = scope.ReadAllText(Path.Join(inner, "f.txt"));
                var listing = scope.List(inner);

                // Assert
                Assert.Equal("NESTED", read);
                Assert.Equal(["f.txt"], listing.Select(entry => entry.Name));
                Assert.Equal(innerFirst ? [tree.R("sub"), tree.Root] : [tree.Root, tree.R("sub")], scope.Roots);
            }
        }
    }

    /// <summary>
    ///     Validates that roots below a folder the process may search but not read (mode 311, so for its owner, the test
    ///     process, <c>-wx</c>: the permissions that 711 gives another user) are created and used in both contained modes:
    ///     the walk by names that classifies the roots passes the folder with a search-only open, so neither a scope of
    ///     two folder roots, nor a root nested in another, nor an absolute link target that lands under a root through
    ///     the folder is refused. Skipped on Windows (no permission bits), when the process can read the folder anyway
    ///     (running as root), and on macOS before 13 (no search-only open).
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void FileScope_Contained_SearchOnlyAncestorOfRoots_CreatedAndWalked()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "POSIX permission bits");
        Assert.SkipWhen(OperatingSystem.IsMacOS() && !OperatingSystem.IsMacOSVersionAtLeast(13), "macOS before 13 has no search-only open");
        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            // Arrange: base/root/anc is mode 711 and holds the roots r1 (with sub) and r2; r1/to-r2 links to r2/g.txt
            using var tree = new TestTree();
            tree.Write("anc/r1/f.txt", "ONE");
            tree.Write("anc/r1/sub/s.txt", "NESTED");
            tree.Write("anc/r2/g.txt", "TWO");
            if (mode == LinkMode.Within)
            {
                tree.SymbolicLink("anc/r1/to-r2", tree.R("anc/r2/g.txt"));
            }

            var anc = tree.R("anc");
            using var searchOnly = tree.MakeSearchOnly("anc");
            Assert.SkipWhen(TestTree.CanList(anc), "the process can read the folder anyway (running as root)");

            // Act
            using var scope = Scope.Contained(tree.Root, [tree.R("anc/r1"), tree.R("anc/r2"), tree.R("anc/r1/sub")], mode);
            var one = scope.ReadAllText(tree.R("anc/r1/f.txt"));
            var two = scope.ReadAllText(tree.R("anc/r2/g.txt"));
            var nested = scope.ReadAllText(tree.R("anc/r1/sub/s.txt"));
            var viaLink = mode == LinkMode.Within ? scope.ReadAllText(tree.R("anc/r1/to-r2")) : "TWO";

            // Assert
            Assert.Equal(["ONE", "TWO", "NESTED", "TWO"], [one, two, nested, viaLink]);
            Assert.Equal(3, scope.Roots.Count);
        }
    }
}
