namespace DemaConsulting.FileScope.Tests.Policy;

/// <summary>
///     Unit tests of the RootSet unit: real-path capture, missing roots, held handles, root lookup, validation, and
///     the fail-closed gate.
/// </summary>
public class RootSetTests
{
    /// <summary>
    ///     Validates that a root given through a link is captured as the real path of the opened folder.
    /// </summary>
    [Fact]
    public void RootSet_Open_RootThroughLink_CapturesRealPath()
    {
        // Arrange: base/alias is a link to base/root
        using var tree = new TestTree();
        TestTree.CreateFolderLink(Path.Join(tree.Base, "alias"), tree.Root);

        // Act
        using var roots = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Base, ["alias"], LinkMode.Block, false);

        // Assert: the requested spelling is kept, the real path is the link's target
        Assert.Equal(Path.Join(tree.Base, "alias"), roots.Roots[0].RequestedPath);
        Assert.Equal(tree.Root, roots.Roots[0].RealPath);
        Assert.True(roots.IsContained);
        Assert.True(roots.HasRaceSafety);
    }

    /// <summary>
    ///     Validates that a missing root and a root that is neither a regular file nor a folder (a device) are refused with
    ///     NotFound and the hint that names both accepted kinds.
    /// </summary>
    [Fact]
    public void RootSet_Open_MissingOrNonRegularRoot_ThrowsNotFound()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = FileSystemPrimitives.ForCurrentPlatform();

        // Act
        var missing = Assert.Throws<PathException>(() => RootSet.Open(primitives, tree.Root, ["missing"], LinkMode.Within, false));
        Assert.Equal(PathFault.NotFound, missing.Fault);
        Assert.SkipWhen(OperatingSystem.IsWindows(), "no device file that a root can name without a drive");
        var device = Assert.Throws<PathException>(() => RootSet.Open(primitives, tree.Root, ["/dev/null"], LinkMode.Within, false));

        // Assert
        Assert.Equal(PathFault.NotFound, device.Fault);
        Assert.Equal("pass an existing regular file or folder as a root", device.Hint);
    }

    /// <summary>
    ///     Validates that a root that is a regular file is held as the folder that holds it plus the file's name, with
    ///     that folder's real path captured, and that the folder handle is closed on disposal.
    /// </summary>
    [Fact]
    public void RootSet_Open_FileRoot_HoldsParentFolderAndLeafUntilDispose()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();

        // Act
        var roots = RootSet.Open(primitives, tree.Root, ["README.md"], LinkMode.Block, false);
        var root = roots.Roots[0];
        var folder = root.Handle;
        var heldBefore = !folder.IsDisposed;
        roots.Dispose();

        // Assert
        Assert.True(heldBefore);
        Assert.True(root.IsFile);
        Assert.Equal("README.md", root.LeafName);
        Assert.Equal(tree.Root, root.RealPath);
        Assert.Equal(tree.Root, root.RequestedPath);
        Assert.Equal(tree.R("README.md"), root.AllowedPath);
        Assert.True(root.IsLocal);
        Assert.True(roots.HasRaceSafety);
        Assert.True(folder.IsDisposed);
    }

    /// <summary>
    ///     Validates that a file root captures the identity of its file when it is opened (and a folder root none): the
    ///     file's, never the folder's, whether the root is opened as the host wrote it or, lying inside another root, from
    ///     that root's handle; it is what the root grants.
    /// </summary>
    [Fact]
    public void RootSet_Open_FileRoot_CapturesTheIdentityOfTheFile()
    {
        // Arrange: root/README.md alone, and root/sub/inner.txt beside the folder root 'root'
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Write("sub/inner.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();

        // Act
        using var alone = RootSet.Open(primitives, tree.Root, ["README.md"], LinkMode.Block, false);
        using var nested = RootSet.Open(primitives, tree.Root, [tree.Root, "sub/inner.txt"], LinkMode.Within, false);

        // Assert
        Assert.Equal(IdentityOf(primitives, tree.R("README.md")), alone.Roots[0].LeafIdentity);
        Assert.NotEqual(alone.Roots[0].FolderIdentity, alone.Roots[0].LeafIdentity);
        Assert.Null(nested.Roots[0].LeafIdentity);
        Assert.Equal(IdentityOf(primitives, tree.R("sub/inner.txt")), nested.Roots[1].LeafIdentity);
        Assert.Equal(IdentityOf(primitives, tree.R("sub")), nested.Roots[1].FolderIdentity);

        // The file's handle is kept where that blocks nobody (so its inode cannot be reused), and closed with the root
        var pins = new[] { alone.Roots[0].LeafPin, nested.Roots[1].LeafPin };
        Assert.All(pins, pin => Assert.Equal(!primitives.OpenedNamesPinned, pin is { IsDisposed: false }));
        Assert.Null(nested.Roots[0].LeafPin);
        alone.Dispose();
        nested.Dispose();
        Assert.All(pins, pin => Assert.True(pin is null || pin.IsDisposed));
    }

    /// <summary>
    ///     Reads the identity of an entry from a handle opened by path.
    /// </summary>
    /// <param name="primitives">The primitives.</param>
    /// <param name="path">The full path.</param>
    /// <returns>The identity.</returns>
    private static FileIdentity IdentityOf(IFileSystemPrimitives primitives, string path)
    {
        using var handle = primitives.OpenRoot(path);
        return primitives.GetInfo(handle).Identity;
    }

    /// <summary>
    ///     Validates that the roots below a folder the process may search but not read are opened (the walk by names that
    ///     classifies them passes the folder with a search-only open), and that an absolute link target through that
    ///     folder lands under the root by names, in both contained modes. Skipped on Windows, as root, and before macOS 13.
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void RootSet_Open_RootsBelowSearchOnlyFolder_OpenedAndLandedByNames()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "POSIX permission bits");
        Assert.SkipWhen(OperatingSystem.IsMacOS() && !OperatingSystem.IsMacOSVersionAtLeast(13), "macOS before 13 has no search-only open");
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("anc/r1/f.txt");
            tree.Write("anc/r2/g.txt");
            using var searchOnly = tree.MakeSearchOnly("anc");
            Assert.SkipWhen(TestTree.CanList(tree.R("anc")), "the process can read the folder anyway (running as root)");

            // Act
            using var roots = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, [tree.R("anc/r1"), tree.R("anc/r2")], mode, false);
            var landed = roots.Land(FsPath.Resolve(tree.Root, tree.R("anc/r2/g.txt"), roots.Rules), PathWalker.MaxLinks);

            // Assert
            Assert.Equal(2, roots.Roots.Count);
            Assert.NotNull(landed);
            Assert.Same(roots.Roots[1], landed.Root);
            Assert.Equal(["g.txt"], landed.Below);
        }
    }

    /// <summary>
    ///     Validates that a folder root is not a file root (no leaf name) and allows its own real path.
    /// </summary>
    [Fact]
    public void RootSet_Open_FolderRoot_IsNotAFileRoot()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        using var roots = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Base, ["root"], LinkMode.Within, false);

        // Assert
        Assert.False(roots.Roots[0].IsFile);
        Assert.Null(roots.Roots[0].LeafName);
        Assert.Equal(roots.Roots[0].RealPath, roots.Roots[0].AllowedPath);
    }

    /// <summary>
    ///     Validates that a file root written as a link keeps the link's own name as the leaf, as for a link inside a
    ///     folder root: the link is not followed at creation, so only that name is admitted, not the target's name.
    /// </summary>
    [Fact]
    public void RootSet_Open_FileRootGivenAsLink_KeepsTheLinkNameAsTheLeaf()
    {
        // Arrange: alias.txt is a symbolic link to real.txt
        using var tree = new TestTree();
        tree.Write("real.txt");
        tree.SymbolicLink("alias.txt", tree.R("real.txt"));

        // Act
        using var roots = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, ["alias.txt"], LinkMode.Within, false);
        var root = roots.Roots[0];

        // Assert
        Assert.True(root.IsFile);
        Assert.Equal("alias.txt", root.LeafName);
        Assert.Equal(tree.Root, root.RealPath);
        Assert.NotNull(roots.RootFor(FsPath.Resolve(tree.Root, "alias.txt", roots.Rules)));
        Assert.Null(roots.RootFor(FsPath.Resolve(tree.Root, "real.txt", roots.Rules)));
    }

    /// <summary>
    ///     Validates that a file root is classified as local only when both the file and the folder held for it are on a
    ///     known local file system: a file on an unknown or network file system is not local even when its folder is, and
    ///     a folder that is not local makes it not local too.
    /// </summary>
    [Fact]
    public void RootSet_Open_FileRootFileOrFolderNotLocal_ClassifiedNotLocal()
    {
        // Arrange: /ok/f.txt is local in a local folder; the others differ in the file's or the folder's file system
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix, Walkable = true };
        primitives.Existing.Add("/");
        var file = ScriptedPrimitives.Folder with { Kind = EntryKind.File };
        primitives.Facts["/ok"] = ScriptedPrimitives.Folder;
        primitives.Facts["/ok/f.txt"] = file;
        primitives.Facts["/fileUnknown"] = ScriptedPrimitives.Folder;
        primitives.Facts["/fileUnknown/f.txt"] = file with { Locality = FileSystemLocality.Unknown };
        primitives.Facts["/fileNetwork"] = ScriptedPrimitives.Folder;
        primitives.Facts["/fileNetwork/f.txt"] = file with { Locality = FileSystemLocality.Network };
        primitives.Facts["/folderUnknown"] = ScriptedPrimitives.Folder with { Locality = FileSystemLocality.Unknown };
        primitives.Facts["/folderUnknown/f.txt"] = file;

        // Act
        using var roots = RootSet.Open(
            primitives,
            "/",
            ["/ok/f.txt", "/fileUnknown/f.txt", "/fileNetwork/f.txt", "/folderUnknown/f.txt"],
            LinkMode.Within,
            acceptReducedGuarantees: true);
        using var local = RootSet.Open(primitives, "/", ["/ok/f.txt"], LinkMode.Block, false);

        // Assert
        Assert.All(roots.Roots, root => Assert.True(root.IsFile));
        Assert.Equal([true, false, false, false], roots.Roots.Select(root => root.IsLocal));
        Assert.False(roots.HasRaceSafety);
        Assert.True(local.HasRaceSafety);
    }

    /// <summary>
    ///     Validates that, under the Windows rules, a file root written with a short (8.3) name is refused with ShortName
    ///     when the scope is created (every later access spells the long name, which the alias would not admit), while a
    ///     folder root written the same way and a short-name-shaped file name under the POSIX rules are accepted.
    /// </summary>
    [Fact]
    public void RootSet_Open_FileRootWithShortName_RefusedOnlyForFileRootsUnderWindowsRules()
    {
        // Arrange
        var windows = new ScriptedPrimitives { Rules = PathRules.Windows };
        windows.Existing.Add(@"C:\root");
        windows.Existing.Add(@"C:\root\LONGFO~1");
        windows.Facts[@"C:\root\LONGFI~1.TXT"] = ScriptedPrimitives.Folder with { Kind = EntryKind.File };
        var posix = new ScriptedPrimitives { Rules = PathRules.Posix };
        posix.Existing.Add("/root");
        posix.Facts["/root/LONGFI~1.TXT"] = ScriptedPrimitives.Folder with { Kind = EntryKind.File };

        // Act
        var refused = Assert.Throws<PathException>(() => RootSet.Open(windows, @"C:\root", ["LONGFI~1.TXT"], LinkMode.Block, false));
        using var folder = RootSet.Open(windows, @"C:\root", ["LONGFO~1"], LinkMode.Block, false);
        using var tilde = RootSet.Open(posix, "/root", ["LONGFI~1.TXT"], LinkMode.Block, false);

        // Assert
        Assert.Equal(PathFault.ShortName, refused.Fault);
        Assert.Equal("LONGFI~1.TXT", refused.Input);
        Assert.False(folder.Roots[0].IsFile);
        Assert.Equal("LONGFI~1.TXT", tilde.Roots[0].LeafName);
    }

    /// <summary>
    ///     Validates that opening a file root closes every handle it opened when it fails after opening the file or after
    ///     opening the folder that holds it, whatever the failure.
    /// </summary>
    [Fact]
    public void RootSet_Open_FileRootFailsMidway_ClosesEveryHandle()
    {
        foreach (var failAt in new[] { PrimitiveOperation.OpenRoot, PrimitiveOperation.GetInfo })
        {
            // Arrange: fail on the second call, which is the one for the folder that holds the file
            using var tree = new TestTree();
            tree.Write("README.md");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            var calls = 0;
            primitives.Before = (operation, _) =>
            {
                if (operation == failAt && ++calls == 2)
                {
                    throw new InvalidOperationException("injected");
                }
            };

            // Act
            var error = Assert.Throws<InvalidOperationException>(() => RootSet.Open(primitives, tree.Root, ["README.md"], LinkMode.Block, false));

            // Assert
            Assert.Equal("injected", error.Message);
            Assert.Empty(primitives.Leaked());
        }
    }

    /// <summary>
    ///     Validates that a file root matches exactly its own path: the file itself, and by its requested spelling, but
    ///     never a path below it, a longer name that starts with its name, a sibling, its folder, or the folder above;
    ///     a case variant matches only where the platform ignores case.
    /// </summary>
    [Fact]
    public void RootSet_RootFor_FileRoot_MatchesExactPathOnly()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Write("README.md.bak");
        tree.Write("other.txt");
        using var roots = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, ["README.md"], LinkMode.Block, false);
        var forms = new[]
        {
            "README.md/x", "README.md.bak", "README.mdx", "README.m", "README", "other.txt", ".", "README.md/..", "..", "../README.md", "sub/README.md",
        };

        // Act
        var exact = roots.RootFor(FsPath.Resolve(tree.Root, "README.md", roots.Rules));
        var dotted = roots.RootFor(FsPath.Resolve(tree.Root, "./sub/../README.md", roots.Rules));
        var variant = roots.RootFor(FsPath.Resolve(tree.Root, "readme.md", roots.Rules));

        // Assert
        Assert.Equal("README.md", exact!.Value.Root.LeafName);
        Assert.Equal(["README.md"], exact.Value.Relative);
        Assert.NotNull(dotted);
        Assert.Equal(tree.IgnoresCase(), variant is not null);
        Assert.Multiple(forms.Select(form => (Action)(() =>
            Assert.Null(roots.RootFor(FsPath.Resolve(tree.Root, form, roots.Rules))))).ToArray());
    }

    /// <summary>
    ///     Validates that a folder root that contains the path is preferred over a file root that names the same file, so
    ///     a file root only adds its file to the grant and never narrows a folder root, while a file root still admits its
    ///     file where no folder root does.
    /// </summary>
    [Fact]
    public void RootSet_RootFor_FileRootInsideFolderRoot_FolderRootPreferred()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Write("other.txt");
        tree.Write("sub/inner.txt");
        using var roots = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, ["README.md", "sub/inner.txt", "."], LinkMode.Block, false);
        using var fileOnly = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, ["README.md"], LinkMode.Block, false);

        // Act
        var file = roots.RootFor(FsPath.Resolve(tree.Root, "README.md", roots.Rules));
        var deeper = roots.RootFor(FsPath.Resolve(tree.Root, "sub/inner.txt", roots.Rules));
        var other = roots.RootFor(FsPath.Resolve(tree.Root, "other.txt", roots.Rules));
        var alone = fileOnly.RootFor(FsPath.Resolve(tree.Root, "README.md", fileOnly.Rules));

        // Assert
        Assert.False(file!.Value.Root.IsFile);
        Assert.Equal(["README.md"], file.Value.Relative);
        Assert.False(deeper!.Value.Root.IsFile);
        Assert.Equal(["sub", "inner.txt"], deeper.Value.Relative);
        Assert.False(other!.Value.Root.IsFile);
        Assert.True(alone!.Value.Root.IsFile);
    }

    /// <summary>
    ///     Validates that the real-path lookup matches a file root only by the exact real path of the file.
    /// </summary>
    [Fact]
    public void RootSet_RootForRealPath_FileRoot_ExactOnly()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        using var roots = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, ["README.md"], LinkMode.Block, false);

        // Act / Assert
        Assert.True(roots.RootForRealPath(tree.R("README.md"))!.IsFile);
        Assert.Null(roots.RootForRealPath(tree.R("README.md.bak")));
        Assert.Null(roots.RootForRealPath(tree.R("README.md") + Path.DirectorySeparatorChar + "x"));
        Assert.Null(roots.RootForRealPath(tree.Root));
    }

    /// <summary>
    ///     Validates that the root of a folder is found by its identity: a folder root holds its folder with any names
    ///     below it, a file root holds only the folder that holds its file and only with exactly its name below, a
    ///     folder root is preferred over a file root of the same folder, and of equal roots the first given is taken.
    /// </summary>
    [Fact]
    public void RootSet_RootAt_FolderAndFileRoots_ByIdentityFolderRootPreferred()
    {
        // Arrange: root/README.md as a file root and root/sub as a folder root; then the same with root as a folder root
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Folder("sub");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var mixed = RootSet.Open(primitives, tree.Root, ["README.md", "sub"], LinkMode.Block, false);
        using var preferred = RootSet.Open(primitives, tree.Root, ["README.md", "."], LinkMode.Block, false);
        using var twice = RootSet.Open(primitives, tree.Root, [".", tree.Root], LinkMode.Block, false);
        var folder = mixed.Roots[0].FolderIdentity;
        var sub = mixed.Roots[1].FolderIdentity;

        // Act / Assert
        Assert.Same(mixed.Roots[0], mixed.RootAt(folder, ["README.md"]));
        Assert.Null(mixed.RootAt(folder, ["other.txt"]));
        Assert.Null(mixed.RootAt(folder, ["README.md", "x"]));
        Assert.Null(mixed.RootAt(folder, []));
        Assert.Same(mixed.Roots[1], mixed.RootAt(sub, []));
        Assert.Same(mixed.Roots[1], mixed.RootAt(sub, ["x", "y"]));
        Assert.Same(preferred.Roots[1], preferred.RootAt(folder, ["README.md"]));
        Assert.Same(preferred.Roots[1], preferred.RootAt(folder, ["anything"]));
        Assert.Same(twice.Roots[0], twice.RootAt(folder, ["x"]));
        Assert.Null(twice.RootAt(new FileIdentity(1, 2), ["x"]));
    }

    /// <summary>
    ///     Validates where an absolute target lands: a target that stands in the root through the root's own path, an
    ///     alias of the root, an alias of a folder above it, or a chain of aliases lands under the root with the names
    ///     below it; the root itself lands with no names; a sibling whose name starts with the root's name and the outside
    ///     folder (reached directly or through an alias of the base) land nowhere; a target that is gone below the root
    ///     lands (what is below is the held walk's to find); and the
    ///     links the walk reads count against the limit it is given.
    /// </summary>
    [Fact]
    public void RootSet_Land_AbsoluteTargets_LandByIdentityNotByText()
    {
        // Arrange: aliases of the root, of the base folder, and of the first alias; a sibling root2
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        var aliasOfRoot = Path.Join(tree.Base, "alias-of-root");
        var aliasOfBase = Path.Join(tree.Base, "alias-of-base");
        var aliasOfAlias = Path.Join(tree.Base, "alias-of-alias");
        TestTree.CreateFolderLinkToLink(aliasOfRoot, tree.Root);
        TestTree.CreateFolderLinkToLink(aliasOfBase, tree.Base);
        TestTree.CreateFolderLinkToLink(aliasOfAlias, aliasOfRoot);
        Directory.CreateDirectory(tree.Root + "2");
        using var roots = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Base, [tree.Root], LinkMode.Within, false);
        Landed? Land(string target, int maxLinks = PathWalker.MaxLinks) => roots.Land(FsPath.Resolve(tree.Base, target, roots.Rules), maxLinks);

        // Act
        var own = Land(tree.R("real"));
        var viaAlias = Land(Path.Join(aliasOfRoot, "real"));
        var viaBase = Land(Path.Join(aliasOfBase, "root", "real"));
        var viaChain = Land(Path.Join(aliasOfAlias, "real"));
        var itself = Land(aliasOfAlias);
        var sibling = Land(tree.Root + "2");
        var outside = Land(tree.Outside);
        var outsideViaBase = Land(Path.Join(aliasOfBase, "outside"));
        var gone = Land(tree.R("real/missing/deeper"));
        var noLinks = Land(Path.Join(aliasOfRoot, "real"), maxLinks: 0);
        var oneLink = Land(Path.Join(aliasOfRoot, "real"), maxLinks: 1);
        var chainShort = Land(Path.Join(aliasOfAlias, "real"), maxLinks: 1);

        // Assert
        Assert.All(new[] { own, viaAlias, viaBase, viaChain, itself }, landed => Assert.Same(roots.Roots[0], landed!.Root));
        Assert.Equal(["real"], own!.Below);
        Assert.Equal(0, own.Links);
        Assert.Equal(["real"], viaAlias!.Below);
        Assert.Equal(1, viaAlias.Links);
        Assert.Equal(["real"], viaBase!.Below);
        Assert.Equal(["real"], viaChain!.Below);
        Assert.Equal(2, viaChain.Links);
        Assert.Empty(itself!.Below);
        Assert.All(new[] { sibling, outside, outsideViaBase, noLinks, chainShort }, landed => Assert.Null(landed));
        Assert.Equal(["real", "missing", "deeper"], gone!.Below);
        Assert.Equal(1, oneLink!.Links);
    }

    /// <summary>
    ///     Validates that an absolute target lands under a file root only with exactly its name below the folder that
    ///     holds it, and under the outermost root when a root lies inside another, so the grant is the same.
    /// </summary>
    [Fact]
    public void RootSet_Land_FileRootAndNestedRoot_FileNameOnlyAndOutermostRoot()
    {
        // Arrange: root/README.md as a file root; second scope: root and root/sub as roots
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Write("other.txt");
        tree.Write("sub/f.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var fileRoot = RootSet.Open(primitives, tree.Base, [tree.R("README.md")], LinkMode.Within, false);
        using var nested = RootSet.Open(primitives, tree.Base, [tree.R("sub"), tree.Root], LinkMode.Within, false);
        Landed? LandIn(RootSet roots, string target) => roots.Land(FsPath.Resolve(tree.Base, target, roots.Rules), PathWalker.MaxLinks);

        // Act
        var file = LandIn(fileRoot, tree.R("README.md"));
        var sibling = LandIn(fileRoot, tree.R("other.txt"));
        var folder = LandIn(fileRoot, tree.Root);
        var below = LandIn(fileRoot, tree.R("README.md/x"));
        var inner = LandIn(nested, tree.R("sub/f.txt"));

        // Assert
        Assert.True(file!.Root.IsFile);
        Assert.Equal(["README.md"], file.Below);
        Assert.All(new[] { sibling, folder, below }, landed => Assert.Null(landed));
        Assert.Equal(tree.Root, inner!.Root.RealPath);
        Assert.Equal(["sub", "f.txt"], inner.Below);
    }

    /// <summary>
    ///     Validates that root handles are held in the contained modes until disposal, and none in the follow mode.
    /// </summary>
    [Fact]
    public void RootSet_Open_ContainedMode_HoldsHandlesUntilDispose()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var follow = RootSet.Open(primitives, tree.Base, [], LinkMode.Follow, false);
        var roots = RootSet.Open(primitives, tree.Base, ["root"], LinkMode.Within, false);
        var handle = roots.Roots[0].Handle;

        // Act
        var heldBefore = !handle.IsDisposed;
        roots.Dispose();

        // Assert
        Assert.True(heldBefore);
        Assert.True(handle.IsDisposed);
        Assert.Empty(follow.Roots);
        Assert.False(follow.IsContained);
    }

    /// <summary>
    ///     Validates that the deepest root containing a path is chosen, by its requested or its real spelling.
    /// </summary>
    [Fact]
    public void RootSet_RootFor_NestedRootsAndSpellings_DeepestWins()
    {
        // Arrange: scripted roots /a and /a/b, where /alias reports the real path /a/b
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix, Walkable = true };
        primitives.Existing.UnionWith(["/", "/a", "/alias"]);
        primitives.RealPaths["/alias"] = "/a/b";
        using var roots = RootSet.Open(primitives, "/", ["/a", "/alias"], LinkMode.Block, false);

        // Act
        var deep = roots.RootFor(FsPath.Resolve("/", "/a/b/c", PathRules.Posix));
        var viaAlias = roots.RootFor(FsPath.Resolve("/", "/alias/c", PathRules.Posix));
        var shallow = roots.RootFor(FsPath.Resolve("/", "/a/x", PathRules.Posix));
        var none = roots.RootFor(FsPath.Resolve("/", "/other", PathRules.Posix));

        // Assert
        Assert.Equal("/alias", deep!.Value.Root.RequestedPath);
        Assert.Equal(["c"], deep.Value.Relative);
        Assert.Equal(["c"], viaAlias!.Value.Relative);
        Assert.Equal("/a", shallow!.Value.Root.RequestedPath);
        Assert.Null(none);
    }

    /// <summary>
    ///     Validates that the real-path lookup chooses the deepest root whose real path contains a real path.
    /// </summary>
    [Fact]
    public void RootSet_RootForRealPath_OutsideAndInside_Resolved()
    {
        // Arrange
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        primitives.Existing.Add("/r");
        using var roots = RootSet.Open(primitives, "/", ["/r"], LinkMode.Within, false);

        // Act / Assert
        Assert.NotNull(roots.RootForRealPath("/r/x"));
        Assert.Null(roots.RootForRealPath("/r-other/x"));
    }

    /// <summary>
    ///     Validates that the root set opens a contained root set on primitives without race-safe operations, keeping
    ///     them and reporting no race safety: the fail-closed decision belongs to the scope, not the root set.
    /// </summary>
    [Fact]
    public void RootSet_Open_PrimitivesWithoutRaceSafety_KeptWithoutRaceSafety()
    {
        // Arrange: primitives without any capability, and primitives without the write operations
        var none = new ScriptedPrimitives { Rules = PathRules.Posix, Capabilities = PrimitiveCapabilities.None };
        none.Existing.Add("/r");
        var readOnly = new ScriptedPrimitives { Rules = PathRules.Posix, Capabilities = PrimitiveCapabilities.RaceSafeRead };
        readOnly.Existing.Add("/r");

        // Act
        using var block = RootSet.Open(none, "/", ["/r"], LinkMode.Block, false);
        using var within = RootSet.Open(readOnly, "/", ["/r"], LinkMode.Within, false);
        using var follow = RootSet.Open(none, "/", [], LinkMode.Follow, false);

        // Assert
        Assert.Same(none, block.Primitives);
        Assert.False(block.HasRaceSafety);
        Assert.False(within.HasRaceSafety);
        Assert.True(follow.HasRaceSafety);
    }

    /// <summary>
    ///     Validates the arguments: a fully qualified base, roots only in the contained modes, and at least one root there.
    /// </summary>
    [Fact]
    public void RootSet_Open_InvalidArguments_Refused()
    {
        // Arrange
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        primitives.Existing.Add("/r");

        // Act / Assert
        Assert.Equal(PathFault.Unsupported, Assert.Throws<PathException>(() => RootSet.Open(primitives, "relative", ["/r"], LinkMode.Block, false)).Fault);
        Assert.Equal(PathFault.InvalidOption, Assert.Throws<PathException>(() => RootSet.Open(primitives, "/", ["/r"], LinkMode.Follow, false)).Fault);
        Assert.Equal(PathFault.InvalidOption, Assert.Throws<PathException>(() => RootSet.Open(primitives, "/", [], LinkMode.Within, false)).Fault);
    }

    /// <summary>
    ///     Validates that a root on an unknown or a network file system, and a root written as a network path whatever its
    ///     server reports, are opened and classified as not local, which makes the set report no race safety, while a set
    ///     whose roots are all local reports race safety.
    /// </summary>
    [Fact]
    public void RootSet_Open_RootsNotLocal_ClassifiedWithoutRaceSafety()
    {
        // Arrange: /a local, /b unknown, /share network; \\server\share reports a local file system, as an SMB server may
        var posix = new ScriptedPrimitives { Rules = PathRules.Posix, Walkable = true };
        posix.Existing.UnionWith(["/", "/a"]);
        posix.Facts["/b"] = ScriptedPrimitives.Folder with { Locality = FileSystemLocality.Unknown };
        posix.Facts["/share"] = ScriptedPrimitives.Folder with { Locality = FileSystemLocality.Network };
        var windows = new ScriptedPrimitives { Rules = PathRules.Windows, Walkable = true };
        windows.Existing.UnionWith([@"C:\", @"C:\root", @"\\server\share", @"\\server\share\"]);

        // Act
        using var mixed = RootSet.Open(posix, "/", ["/a", "/b", "/share"], LinkMode.Within, false);
        using var local = RootSet.Open(posix, "/", ["/a"], LinkMode.Block, false);
        using var unc = RootSet.Open(windows, @"C:\root", [@"C:\root", @"\\server\share"], LinkMode.Within, acceptReducedGuarantees: true);

        // Assert
        Assert.Equal([true, false, false], mixed.Roots.Select(root => root.IsLocal));
        Assert.False(mixed.HasRaceSafety);
        Assert.Same(posix, mixed.Primitives);
        Assert.True(local.HasRaceSafety);
        Assert.True(unc.Roots[0].IsLocal);
        Assert.False(unc.Roots[1].IsLocal);
        Assert.True(unc.AcceptsReducedGuarantees);
    }

    /// <summary>
    ///     Validates that every held root keeps the identity read from its handle, so an entry is recognized as a held
    ///     root by identity (the exception to the mount boundary) and any other entry is not.
    /// </summary>
    [Fact]
    public void RootSet_Open_RootIdentity_IsRoot()
    {
        // Arrange: two roots that are two folders of their own, whose identities the platform reports
        using var tree = new TestTree();
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        FileIdentity IdentityOf(string folder)
        {
            using var handle = primitives.OpenRoot(folder);
            return primitives.GetInfo(handle).Identity;
        }

        var first = IdentityOf(tree.Root);
        var second = IdentityOf(tree.Outside);

        // Act
        using var roots = RootSet.Open(primitives, tree.Root, [tree.Root, tree.Outside], LinkMode.Within, false);

        // Assert
        Assert.Equal([first, second], roots.Roots.Select(root => root.Identity!.Value));
        Assert.True(roots.IsRoot(second));
        Assert.True(roots.IsRoot(first));
        Assert.False(roots.IsRoot(second with { FileId = second.FileId + 1 }));
    }

    /// <summary>
    ///     Validates the identity decisions a move takes: a folder that is a root, or holds one anywhere below it (the
    ///     folder that holds the root, and every folder above), is told by the folders the root's held handle stands in now,
    ///     and a sibling, a child of the root, and an unrelated folder are not; a folder is inside itself and its ancestors;
    ///     the file of a file root is recognized by its identity.
    /// </summary>
    [Fact]
    public void RootSet_HoldsRoot_RootHolderAndOthers_ToldByIdentity()
    {
        // Arrange: root/outer/inner is the root; root/outer/sibling, root/outer/inner/child, and outside are not
        using var tree = new TestTree();
        tree.Write("outer/inner/child/c.txt");
        tree.Folder("outer/sibling");
        tree.Write("outer/file.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        FileIdentity IdentityOf(string path)
        {
            using var handle = primitives.OpenRoot(path);
            return primitives.GetInfo(handle).Identity;
        }

        using var roots = RootSet.Open(primitives, tree.Root, [tree.R("outer/inner"), tree.R("outer/file.txt")], LinkMode.Within, false);
        using var child = primitives.OpenRoot(tree.R("outer/inner/child"));
        using var sibling = primitives.OpenRoot(tree.R("outer/sibling"));

        // Act and assert: the root itself and every folder above it hold a root
        Assert.True(roots.HoldsRoot(IdentityOf(tree.R("outer/inner"))));
        Assert.True(roots.HoldsRoot(IdentityOf(tree.R("outer"))));
        Assert.True(roots.HoldsRoot(IdentityOf(tree.Root)));
        Assert.True(roots.HoldsRoot(IdentityOf(tree.Base)));

        // Assert: a child of the root, a sibling, and the outside do not
        Assert.False(roots.HoldsRoot(IdentityOf(tree.R("outer/inner/child"))));
        Assert.False(roots.HoldsRoot(IdentityOf(tree.R("outer/sibling"))));
        Assert.False(roots.HoldsRoot(IdentityOf(tree.Outside)));

        // Assert: a folder stands inside itself and its ancestors, and not inside a child or a sibling
        Assert.True(roots.StandsInside(child, IdentityOf(tree.R("outer/inner/child"))));
        Assert.True(roots.StandsInside(child, IdentityOf(tree.R("outer/inner"))));
        Assert.True(roots.StandsInside(child, IdentityOf(tree.Root)));
        Assert.False(roots.StandsInside(sibling, IdentityOf(tree.R("outer/inner"))));
        Assert.False(roots.StandsInside(sibling, IdentityOf(tree.R("outer/inner/child"))));

        // Assert: the file of a file root is told by its identity
        var fileIdentity = primitives.StatChild(roots.Roots[1].Handle, "file.txt")!.Identity;
        Assert.True(roots.IsFileRootLeaf(fileIdentity));
        Assert.False(roots.IsFileRootLeaf(IdentityOf(tree.R("outer/sibling"))));
        Assert.Equal(tree.R("outer"), roots.Roots[1].RealPath);
    }

    /// <summary>
    ///     Validates that a folder whose place cannot be told (its handle reports no real path) is unknown, never a no: a
    ///     root whose place is unknown is treated as held, so no folder is moved on a guess, and a scope without roots (the
    ///     follow mode) holds none.
    /// </summary>
    [Fact]
    public void RootSet_HoldsRoot_UnknownPlace_FailsClosed()
    {
        // Arrange: a root set opened normally, then every real path reported as unknown
        using var tree = new TestTree();
        tree.Folder("elsewhere");
        var injecting = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var roots = RootSet.Open(injecting, tree.Root, [tree.Root], LinkMode.Within, false);
        using var follow = RootSet.Open(injecting, tree.Root, [], LinkMode.Follow, false);
        using var elsewhere = FileSystemPrimitives.ForCurrentPlatform().OpenRoot(tree.R("elsewhere"));
        var identity = FileSystemPrimitives.ForCurrentPlatform().GetInfo(elsewhere).Identity;
        var known = roots.HoldsRoot(identity);
        injecting.MapRealPath = _ => null;

        // Act
        var unknown = roots.HoldsRoot(identity);
        var unknownInside = roots.StandsInside(elsewhere, identity);

        // Assert
        Assert.False(known);
        Assert.True(unknown);
        Assert.Null(unknownInside);
        Assert.False(follow.HoldsRoot(identity));
    }

    /// <summary>
    ///     Validates that a root inside another root is opened through the outer root: with 'root/vendor' a link to the
    ///     outside folder, the root 'root/vendor/styles' is refused when the root set is opened, in both contained modes
    ///     and both root orders. The block mode names the refused link (LinkRefused); the within mode refuses a link whose
    ///     target is under no root (OutsideRoots). The message names the root and the fix, and no handle is left open.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="innerFirst">True to give the inner root before the outer one.</param>
    [Theory]
    [InlineData(LinkMode.Block, false)]
    [InlineData(LinkMode.Block, true)]
    [InlineData(LinkMode.Within, false)]
    [InlineData(LinkMode.Within, true)]
    public void RootSet_Open_NestedRootThroughLink_CreationRefused(LinkMode mode, bool innerFirst)
    {
        // Arrange: root/vendor is a link to outside, which holds the folder styles
        using var tree = new TestTree();
        tree.FolderLink("vendor", tree.Outside);
        Directory.CreateDirectory(tree.O("styles"));
        var inner = tree.R("vendor/styles");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());

        // Act
        var error = Assert.Throws<PathAccessException>(
            () => RootSet.Open(primitives, tree.Base, innerFirst ? [inner, tree.Root] : [tree.Root, inner], mode, false));

        // Assert
        Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, error.Fault);
        Assert.Equal(inner, error.Input);
        Assert.Equal(mode == LinkMode.Block ? tree.R("vendor") : null, error.LinkPath);
        Assert.Contains("this root is inside another root of the scope", error.Message);
        Assert.Contains("name the root by its real path", error.Message);

        // The refusal names the link of the caller's own text (never its target), also at Within where it carries no LinkPath
        Assert.Contains($"'{tree.R("vendor")}'", error.Message);
        Assert.DoesNotContain(tree.Outside, error.Message);
    }

    /// <summary>
    ///     Validates that a nested root is refused when the link on its way is a symbolic link, where the machine can
    ///     create one (a symbolic link needs a privilege on Windows, where the test is skipped without it).
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [InlineData(LinkMode.Block)]
    [InlineData(LinkMode.Within)]
    public void RootSet_Open_NestedRootThroughSymbolicLink_CreationRefused(LinkMode mode)
    {
        // Arrange: root/vendor is a symbolic link to outside, which holds the folder styles
        using var tree = new TestTree();
        tree.SymbolicLink("vendor", tree.Outside, folder: true);
        Directory.CreateDirectory(tree.O("styles"));
        var inner = tree.R("vendor/styles");

        // Act
        var error = Assert.Throws<PathAccessException>(() => RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Base, [tree.Root, inner], mode, false));

        // Assert
        Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, error.Fault);
        Assert.Equal(inner, error.Input);
    }

    /// <summary>
    ///     Validates that a nested root that is itself a link is decided by the link mode: the block mode refuses it
    ///     naming the root as the link, and the within mode follows it when its target is under the outer root.
    /// </summary>
    [Fact]
    public void RootSet_Open_NestedRootThatIsALink_BlockRefusesWithinFollowsInsideTarget()
    {
        // Arrange: root/alias is a link to root/real
        using var tree = new TestTree();
        tree.Folder("real");
        tree.FolderLink("alias", tree.R("real"));
        var primitives = FileSystemPrimitives.ForCurrentPlatform();

        // Act
        var block = Assert.Throws<PathAccessException>(() => RootSet.Open(primitives, tree.Base, [tree.Root, tree.R("alias")], LinkMode.Block, false));
        using var within = RootSet.Open(primitives, tree.Base, [tree.Root, tree.R("alias")], LinkMode.Within, false);

        // Assert
        Assert.Equal(PathFault.LinkRefused, block.Fault);
        Assert.Equal(tree.R("alias"), block.LinkPath);
        Assert.Equal(tree.R("alias"), within.Roots[1].RequestedPath);
        Assert.Equal(tree.R("real"), within.Roots[1].RealPath);
    }

    /// <summary>
    ///     Validates that a nested root reached without any link is opened through the outer root and held as any other
    ///     root, in both modes and both root orders: the roots keep the order given, with their real paths and identities,
    ///     and the set is local and race-safe.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="innerFirst">True to give the inner root before the outer one.</param>
    [Theory]
    [InlineData(LinkMode.Block, false)]
    [InlineData(LinkMode.Block, true)]
    [InlineData(LinkMode.Within, false)]
    [InlineData(LinkMode.Within, true)]
    public void RootSet_Open_NestedRootWithoutLinks_OpenedThroughOuterInGivenOrder(LinkMode mode, bool innerFirst)
    {
        // Arrange
        using var tree = new TestTree();
        tree.Folder("sub/inner");
        string[] given = innerFirst ? [tree.R("sub/inner"), tree.Root] : [tree.Root, tree.R("sub/inner")];

        // Act
        using var roots = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Base, given, mode, false);

        // Assert
        Assert.Equal(given, roots.Roots.Select(root => root.RequestedPath));
        Assert.Equal(given, roots.Roots.Select(root => root.RealPath));
        Assert.All(roots.Roots, root => Assert.True(root.IsLocal && !root.IsFile && root.Identity is not null && !root.Handle.IsDisposed));
        Assert.True(roots.HasRaceSafety);
        Assert.Equal(tree.R("sub/inner"), roots.RootFor(FsPath.Resolve(tree.Base, tree.R("sub/inner/x"), roots.Rules))!.Value.Root.RealPath);
    }

    /// <summary>
    ///     Validates that every chain of nested roots (C in B in A) is opened outer-first whatever order the roots are
    ///     given in: without links all six orders open and keep the order, and with a link on the way from B to C all six
    ///     orders refuse C, so the order never changes the grant.
    /// </summary>
    [Fact]
    public void RootSet_Open_ChainOfNestedRoots_OpenedOuterFirstInEveryOrder()
    {
        // Arrange: A is the root, B is root/b, C is root/b/c; and a variant where root/b/lnk links to outside, which holds c
        using var tree = new TestTree();
        tree.Folder("b/c");
        tree.FolderLink("b/lnk", tree.Outside);
        Directory.CreateDirectory(tree.O("c"));
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        string[] plain = [tree.Root, tree.R("b"), tree.R("b/c")];
        string[] linked = [tree.Root, tree.R("b"), tree.R("b/lnk/c")];
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];

        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            foreach (var order in orders)
            {
                // Act
                var given = order.Select(index => plain[index]).ToArray();
                using var roots = RootSet.Open(primitives, tree.Base, given, mode, false);
                var refused = Assert.Throws<PathAccessException>(
                    () => RootSet.Open(primitives, tree.Base, order.Select(index => linked[index]).ToArray(), mode, false));

                // Assert
                Assert.Equal(given, roots.Roots.Select(root => root.RequestedPath));
                Assert.Equal(tree.R("b/lnk/c"), refused.Input);
                Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, refused.Fault);
            }
        }
    }

    /// <summary>
    ///     Validates that duplicate roots are not nested: equal roots are opened as the host wrote them, even through a
    ///     link, and a duplicate of a nested root is opened through the outer root like the root it repeats.
    /// </summary>
    [Fact]
    public void RootSet_Open_DuplicateRoots_NotNested()
    {
        // Arrange: base/alias is a link to root, and root/sub is a folder
        using var tree = new TestTree();
        tree.Folder("sub");
        var alias = Path.Join(tree.Base, "alias");
        TestTree.CreateFolderLink(alias, tree.Root);
        var primitives = FileSystemPrimitives.ForCurrentPlatform();

        // Act
        using var linked = RootSet.Open(primitives, tree.Base, [alias, alias], LinkMode.Block, false);
        using var plain = RootSet.Open(primitives, tree.Base, [tree.Root, tree.R("sub"), tree.R("sub")], LinkMode.Block, false);

        // Assert
        Assert.Equal([tree.Root, tree.Root], linked.Roots.Select(root => root.RealPath));
        Assert.Equal([tree.Root, tree.R("sub"), tree.R("sub")], plain.Roots.Select(root => root.RealPath));
    }

    /// <summary>
    ///     Validates that a root written by the real path of an outer root that was itself given through a link (the case
    ///     of '/var' and '/private/var' on macOS) is still nested: it is opened through the outer root, so a link planted
    ///     below the outer root's real path is refused, in both root orders, and a nested root without a link works.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="innerFirst">True to give the inner root before the outer one.</param>
    [Theory]
    [InlineData(LinkMode.Block, false)]
    [InlineData(LinkMode.Block, true)]
    [InlineData(LinkMode.Within, false)]
    [InlineData(LinkMode.Within, true)]
    public void RootSet_Open_NestedRootNamedByOuterRealPath_OpenedThroughOuter(LinkMode mode, bool innerFirst)
    {
        // Arrange: base/alias is a link to root; the inner roots are written by root's real path
        using var tree = new TestTree();
        tree.Folder("sub");
        tree.FolderLink("vendor", tree.Outside);
        Directory.CreateDirectory(tree.O("styles"));
        var alias = Path.Join(tree.Base, "alias");
        TestTree.CreateFolderLink(alias, tree.Root);
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        string[] Given(string inner) => innerFirst ? [inner, alias] : [alias, inner];

        // Act
        var refused = Assert.Throws<PathAccessException>(() => RootSet.Open(primitives, tree.Base, Given(tree.R("vendor/styles")), mode, false));
        using var roots = RootSet.Open(primitives, tree.Base, Given(tree.R("sub")), mode, false);

        // Assert
        Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, refused.Fault);
        Assert.Equal(tree.R("vendor/styles"), refused.Input);
        Assert.Equal(Given(tree.R("sub")), roots.Roots.Select(root => root.RequestedPath));
    }

    /// <summary>
    ///     Validates that two roots that each lie below the other's real path (each written through the other's folder)
    ///     are placed deterministically and never opened through a link: the root given first is taken as the host's own
    ///     path (its link is read and walked by names), the other is then inside it and is reached by a contained walk,
    ///     which refuses the link at its name; so the scope is refused in both orders, and no handle is left open.
    /// </summary>
    /// <param name="swap">True to give the second root first.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RootSet_Open_RootsContainedInEachOther_FirstGivenIsTheHostsOwnPath(bool swap)
    {
        // Arrange: dirX/la is a link to dirY and dirY/lb is a link to dirX, so each root's path runs through the other
        using var tree = new TestTree();
        Directory.CreateDirectory(Path.Join(tree.Base, "dirX"));
        Directory.CreateDirectory(Path.Join(tree.Base, "dirY"));
        var first = Path.Join(tree.Base, "dirX", "la");
        var second = Path.Join(tree.Base, "dirY", "lb");
        TestTree.CreateFolderLink(first, Path.Join(tree.Base, "dirY"));
        TestTree.CreateFolderLink(second, Path.Join(tree.Base, "dirX"));
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());

        // Act
        var error = Assert.Throws<PathAccessException>(
            () => RootSet.Open(primitives, tree.Base, swap ? [second, first] : [first, second], LinkMode.Block, false));

        // Assert
        Assert.Equal(PathFault.LinkRefused, error.Fault);
        Assert.Equal(swap ? first : second, error.Input);
        Assert.Contains("name the root by its real path", error.Message);
        Assert.Empty(primitives.Leaked());
    }

    /// <summary>
    ///     Validates that a file root nested in another root is opened through it: a file named through a link inside the
    ///     outer root is refused in both modes, while a file reached without a link is held as a file root whose folder
    ///     is the real folder, with the file's name as the one name it admits.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [InlineData(LinkMode.Block)]
    [InlineData(LinkMode.Within)]
    public void RootSet_Open_NestedFileRoot_ThroughLinkRefusedWithoutLinkHeldAsFileRoot(LinkMode mode)
    {
        // Arrange: root/vendor is a link to outside, which holds f.txt; root/sub/a.txt is a plain file
        using var tree = new TestTree();
        tree.FolderLink("vendor", tree.Outside);
        tree.Write("sub/a.txt");
        tree.Write("top.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();

        // Act
        var refused = Assert.Throws<PathAccessException>(() => RootSet.Open(primitives, tree.Base, [tree.Root, tree.R("vendor/f.txt")], mode, false));
        using var roots = RootSet.Open(primitives, tree.Base, [tree.R("sub/a.txt"), tree.Root, tree.R("top.txt")], mode, false);

        // Assert
        Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, refused.Fault);
        Assert.Equal(tree.R("vendor/f.txt"), refused.Input);
        Assert.Equal(["a.txt", null, "top.txt"], roots.Roots.Select(root => root.LeafName));
        Assert.Equal([tree.R("sub"), tree.Root, tree.Root], roots.Roots.Select(root => root.RealPath));
        Assert.Equal(tree.R("sub/a.txt"), roots.Roots[0].AllowedPath);
        Assert.Null(roots.Roots[0].Identity);
        Assert.All(roots.Roots, root => Assert.True(root.IsLocal));
    }

    /// <summary>
    ///     Validates that a nested file root whose own name is a link is decided at creation by the link mode: the block
    ///     mode refuses it naming the root, and the within mode follows it when its target is under the outer root and
    ///     holds the link's own name as the leaf, as for a file root outside any other root.
    /// </summary>
    [Fact]
    public void RootSet_Open_NestedFileRootThatIsALink_BlockRefusesWithinHoldsTheLinkName()
    {
        // Arrange: root/alias.txt is a symbolic link to root/real.txt
        using var tree = new TestTree();
        tree.Write("real.txt");
        tree.SymbolicLink("alias.txt", tree.R("real.txt"));
        var primitives = FileSystemPrimitives.ForCurrentPlatform();

        // Act
        var block = Assert.Throws<PathAccessException>(() => RootSet.Open(primitives, tree.Base, [tree.Root, tree.R("alias.txt")], LinkMode.Block, false));
        using var within = RootSet.Open(primitives, tree.Base, [tree.Root, tree.R("alias.txt")], LinkMode.Within, false);

        // Assert
        Assert.Equal(PathFault.LinkRefused, block.Fault);
        Assert.Equal(tree.R("alias.txt"), block.LinkPath);
        Assert.Equal("alias.txt", within.Roots[1].LeafName);
        Assert.Equal(tree.Root, within.Roots[1].RealPath);
    }

    /// <summary>
    ///     Validates that a missing nested root is refused as any missing root is, with NotFound and the hint that names
    ///     both accepted kinds.
    /// </summary>
    [Fact]
    public void RootSet_Open_NestedRootMissing_RefusedNotFound()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = FileSystemPrimitives.ForCurrentPlatform();

        // Act
        var error = Assert.Throws<PathException>(() => RootSet.Open(primitives, tree.Base, [tree.Root, tree.R("missing/inner")], LinkMode.Block, false));

        // Assert
        Assert.Equal(PathFault.NotFound, error.Fault);
        Assert.Equal(tree.R("missing/inner"), error.Input);
        Assert.Equal("pass an existing regular file or folder as a root", error.Hint);
    }

    /// <summary>
    ///     Validates that a root named inside a file root is refused as a missing root, since a file contains nothing:
    ///     there is no such path to open, and no root is opened through a file root.
    /// </summary>
    [Fact]
    public void RootSet_Open_RootInsideFileRoot_RefusedNotFound()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());

        // Act
        var error = Assert.Throws<PathException>(() => RootSet.Open(primitives, tree.Base, [tree.R("a.txt"), tree.R("a.txt/inner")], LinkMode.Block, false));

        // Assert
        Assert.Equal(PathFault.NotFound, error.Fault);
        Assert.Equal(tree.R("a.txt/inner"), error.Input);
        Assert.Empty(primitives.Leaked());
    }

    /// <summary>
    ///     Validates that a nested root on another mounted file system than the folder that contains it is refused with
    ///     MountCrossing in both modes (a nested root is no longer exempt as a held root), naming the rule, without a
    ///     leaked handle.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [InlineData(LinkMode.Block)]
    [InlineData(LinkMode.Within)]
    public void RootSet_Open_NestedRootOnAnotherMount_RefusedMountCrossing(LinkMode mode)
    {
        // Arrange: root/mnt is on another mount than root
        using var tree = new TestTree();
        tree.Folder("mnt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen((platform.Capabilities & PrimitiveCapabilities.HandleMount) == 0, "the platform reports no mounts");
        var primitives = new FaultInjectingPrimitives(platform) { MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("mnt")) };

        // Act
        var error = Assert.Throws<PathAccessException>(() => RootSet.Open(primitives, tree.Base, [tree.Root, tree.R("mnt")], mode, false));

        // Assert
        Assert.Equal(PathFault.MountCrossing, error.Fault);
        Assert.Equal(tree.R("mnt"), error.Input);
        Assert.Contains("must be on the same mounted file system", error.Message);
        Assert.Empty(primitives.Leaked());
    }

    /// <summary>
    ///     Validates that a nested root that is not on a known local file system is held as not local and the root set
    ///     reports no race safety, so a scope refuses it with NetworkRefused unless it accepted reduced guarantees, as it
    ///     does for any root that is not local.
    /// </summary>
    [Fact]
    public void RootSet_Open_NestedRootNotLocal_ClassifiedNotLocalAndScopeDecides()
    {
        // Arrange: root/net is on a file system of unknown locality
        using var tree = new TestTree();
        tree.Folder("net");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapLocality = (real, locality) => real is not null && real.StartsWith(tree.R("net"), StringComparison.Ordinal) ? FileSystemLocality.Unknown : locality,
        };
        var options = new ScopeOptions { BaseDirectory = tree.Base, LinkMode = LinkMode.Block, Roots = [tree.Root, tree.R("net")] };

        // Act
        using var roots = RootSet.Open(primitives, tree.Base, options.Roots, LinkMode.Block, false);
        var refused = Assert.Throws<PathAccessException>(() => Scope.Create(options, primitives));
        using var accepted = Scope.Create(options with { AcceptReducedGuarantees = true }, primitives);

        // Assert
        Assert.Equal([true, false], roots.Roots.Select(root => root.IsLocal));
        Assert.False(roots.HasRaceSafety);
        Assert.Equal(PathFault.NetworkRefused, refused.Fault);
        Assert.Equal(tree.R("net"), refused.Input);
        Assert.False(accepted.HasRaceSafety);
    }

    /// <summary>
    ///     Validates that, under the Windows rules, a nested root written with a short (8.3) name is refused with
    ///     ShortName (the written-path rules of a walk apply to the segments below the outer root), while a root that is
    ///     not nested keeps being accepted. Skipped where short names are not a rule or are disabled.
    /// </summary>
    [Fact]
    public void RootSet_Open_NestedRootWithShortName_RefusedShortName()
    {
        // Arrange: root/LongFolderName and other/LongFolderName, each with the short name LONGFO~1
        Assert.SkipUnless(OperatingSystem.IsWindows(), "short (8.3) names are a Windows rule");
        using var tree = new TestTree();
        tree.Folder("LongFolderName");
        var other = Path.Join(tree.Base, "other", "LongFolderName");
        Directory.CreateDirectory(other);
        var otherShort = Path.Join(tree.Base, "other", "LONGFO~1");
        Assert.SkipUnless(Directory.Exists(tree.R("LONGFO~1")) && Directory.Exists(otherShort), "8.3 short names are disabled");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();

        // Act
        var error = Assert.Throws<PathException>(() => RootSet.Open(primitives, tree.Base, [tree.Root, tree.R("LONGFO~1")], LinkMode.Block, false));
        using var notNested = RootSet.Open(primitives, tree.Base, [tree.Root, otherShort], LinkMode.Block, false);

        // Assert
        Assert.Equal(PathFault.ShortName, error.Fault);
        Assert.Equal(tree.R("LONGFO~1"), error.Input);
        Assert.Equal(2, notNested.Roots.Count);
        Assert.Equal(other, notNested.Roots[1].RealPath);
    }

    /// <summary>
    ///     Validates that every handle is closed when the root set fails at any primitive operation while it opens a nested
    ///     root, one injected failure after another until the root set opens, for a nested folder root and a nested file
    ///     root.
    /// </summary>
    [Fact]
    public void RootSet_Open_NestedRootFailsMidway_ClosesEveryHandle()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("sub/inner/f.txt");
        var alias = Path.Join(tree.Base, "alias");
        TestTree.CreateFolderLink(alias, tree.Root);
        string[][] cases =
        [
            [tree.Root, tree.R("sub/inner")],
            [tree.Root, tree.R("sub/inner/f.txt")],
            [tree.Root, Path.Join(alias, "sub", "inner")],
            [Path.Join(alias, "sub", "inner", "f.txt"), tree.Root],
        ];

        foreach (var given in cases)
        {
            var failAt = 0;
            var opened = false;
            while (!opened)
            {
                failAt++;
                var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
                var calls = 0;
                primitives.Before = (_, _) =>
                {
                    if (++calls == failAt)
                    {
                        throw new InvalidOperationException("injected");
                    }
                };

                // Act: the injected failure moves one operation later each round, until it is beyond the last operation
                try
                {
                    using var roots = RootSet.Open(primitives, tree.Base, given, LinkMode.Block, false);
                    opened = true;
                }
                catch (InvalidOperationException ex)
                {
                    Assert.Equal("injected", ex.Message);
                }

                // Assert: nothing is left open, whether the root set failed or was disposed
                Assert.Empty(primitives.Leaked());
            }

            Assert.True(failAt > 4, "the failure was injected into every step of opening a nested root");
        }
    }

    /// <summary>
    ///     Validates the reproduction of the nested-root hole that a spelling-based decision left: with 'root/vendor' a
    ///     link to the outside folder and 'base/alias' a link to 'root', the root 'alias/vendor' is not spelled below
    ///     'root', yet the file system walks through 'root' to reach it, so it is nested and refused in both contained
    ///     modes and both root orders, before it can be read or listed. The block mode names the link of the root's own
    ///     text, and no handle is left open.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="innerFirst">True to give the inner root before the outer one.</param>
    [Theory]
    [InlineData(LinkMode.Block, false)]
    [InlineData(LinkMode.Block, true)]
    [InlineData(LinkMode.Within, false)]
    [InlineData(LinkMode.Within, true)]
    public void RootSet_Open_NestedRootThroughAliasOfOuter_RefusedByIdentity(LinkMode mode, bool innerFirst)
    {
        // Arrange: root/vendor links to outside; base/alias links to root, so alias/vendor is the planted link
        using var tree = new TestTree();
        tree.FolderLink("vendor", tree.Outside);
        var alias = Path.Join(tree.Base, "alias");
        TestTree.CreateFolderLink(alias, tree.Root);
        var inner = Path.Join(alias, "vendor");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());

        // Act
        var error = Assert.Throws<PathAccessException>(() =>
        {
            using var roots = RootSet.Open(primitives, tree.Base, innerFirst ? [inner, tree.Root] : [tree.Root, inner], mode, false);
        });

        // Assert
        Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, error.Fault);
        Assert.Equal(inner, error.Input);
        Assert.Equal(mode == LinkMode.Block ? inner : null, error.LinkPath);
        Assert.Contains("name the root by its real path", error.Message);
        Assert.Empty(primitives.Leaked());
    }

    /// <summary>
    ///     Validates that a root that is itself a link to the planted link ('base/shortcut' to 'root/vendor') is nested
    ///     too: the walk follows the link's target name by name and stands in 'root', so the planted link is refused in
    ///     both modes and both orders; the link is not a name the root was written with, so it is not named.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="innerFirst">True to give the inner root before the outer one.</param>
    [Theory]
    [InlineData(LinkMode.Block, false)]
    [InlineData(LinkMode.Block, true)]
    [InlineData(LinkMode.Within, false)]
    [InlineData(LinkMode.Within, true)]
    public void RootSet_Open_RootThatIsALinkToPlantedLink_RefusedByIdentity(LinkMode mode, bool innerFirst)
    {
        // Arrange: root/vendor links to outside; base/shortcut links to root/vendor
        using var tree = new TestTree();
        tree.FolderLink("vendor", tree.Outside);
        var shortcut = Path.Join(tree.Base, "shortcut");
        TestTree.CreateFolderLinkToLink(shortcut, tree.R("vendor"));
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());

        // Act
        var error = Assert.Throws<PathAccessException>(() =>
        {
            using var roots = RootSet.Open(primitives, tree.Base, innerFirst ? [shortcut, tree.Root] : [tree.Root, shortcut], mode, false);
        });

        // Assert
        Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, error.Fault);
        Assert.Equal(shortcut, error.Input);
        Assert.Null(error.LinkPath);
        Assert.Empty(primitives.Leaked());
    }

    /// <summary>
    ///     Validates that a root reached through a link into the middle of another root ('base/shortcut' to 'root/sub',
    ///     with 'root/sub/deep' a link to the outside folder) is nested: the link's target is walked name by name and
    ///     stands in 'root', so 'shortcut/deep' is refused in both modes and both orders, naming the link of the root's
    ///     own text at the block mode.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="innerFirst">True to give the inner root before the outer one.</param>
    [Theory]
    [InlineData(LinkMode.Block, false)]
    [InlineData(LinkMode.Block, true)]
    [InlineData(LinkMode.Within, false)]
    [InlineData(LinkMode.Within, true)]
    public void RootSet_Open_RootThroughLinkIntoMiddleOfOuter_RefusedByIdentity(LinkMode mode, bool innerFirst)
    {
        // Arrange: root/sub/deep links to outside; base/shortcut links to root/sub
        using var tree = new TestTree();
        tree.Folder("sub");
        tree.FolderLink("sub/deep", tree.Outside);
        var shortcut = Path.Join(tree.Base, "shortcut");
        TestTree.CreateFolderLink(shortcut, tree.R("sub"));
        var inner = Path.Join(shortcut, "deep");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());

        // Act
        var error = Assert.Throws<PathAccessException>(() =>
        {
            using var roots = RootSet.Open(primitives, tree.Base, innerFirst ? [inner, tree.Root] : [tree.Root, inner], mode, false);
        });

        // Assert
        Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, error.Fault);
        Assert.Equal(inner, error.Input);
        Assert.Equal(mode == LinkMode.Block ? inner : null, error.LinkPath);
        Assert.Empty(primitives.Leaked());
    }

    /// <summary>
    ///     Validates that a file root named through an alias of the outer root is nested like a folder root: a file
    ///     behind the planted link is refused in both modes and both orders (naming the link at the block mode), while a
    ///     file reached through the alias without a link is held as a file root of the real folder.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="fileFirst">True to give the file root before the outer one.</param>
    [Theory]
    [InlineData(LinkMode.Block, false)]
    [InlineData(LinkMode.Block, true)]
    [InlineData(LinkMode.Within, false)]
    [InlineData(LinkMode.Within, true)]
    public void RootSet_Open_FileRootThroughAliasOfOuter_NestedByIdentity(LinkMode mode, bool fileFirst)
    {
        // Arrange: root/vendor links to outside, which holds secret.txt; root/sub/a.txt is a plain file
        using var tree = new TestTree();
        tree.FolderLink("vendor", tree.Outside);
        tree.Write("sub/a.txt");
        var alias = Path.Join(tree.Base, "alias");
        TestTree.CreateFolderLink(alias, tree.Root);
        var planted = Path.Join(alias, "vendor", "secret.txt");
        var plain = Path.Join(alias, "sub", "a.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        string[] Given(string file) => fileFirst ? [file, tree.Root] : [tree.Root, file];

        // Act
        var refused = Assert.Throws<PathAccessException>(() =>
        {
            using var roots = RootSet.Open(primitives, tree.Base, Given(planted), mode, false);
        });
        using var held = RootSet.Open(primitives, tree.Base, Given(plain), mode, false);

        // Assert
        Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, refused.Fault);
        Assert.Equal(planted, refused.Input);
        Assert.Equal(mode == LinkMode.Block ? Path.Join(alias, "vendor") : null, refused.LinkPath);
        var file = held.Roots[fileFirst ? 0 : 1];
        Assert.Equal("a.txt", file.LeafName);
        Assert.Equal(tree.R("sub"), file.RealPath);
        Assert.Equal(Given(plain), held.Roots.Select(root => root.IsFile ? Path.Join(root.RequestedPath, root.LeafName) : root.RequestedPath));
    }

    /// <summary>
    ///     Validates that a root named through an alias of the outer root, with no link planted inside it, is nested and
    ///     opened through the outer root in both modes and both orders: the roots keep the order given, with the real
    ///     path of the nested root below the outer one, and the set is local and race-safe.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="innerFirst">True to give the inner root before the outer one.</param>
    [Theory]
    [InlineData(LinkMode.Block, false)]
    [InlineData(LinkMode.Block, true)]
    [InlineData(LinkMode.Within, false)]
    [InlineData(LinkMode.Within, true)]
    public void RootSet_Open_RootThroughAliasOfOuterWithoutLinkInside_OpenedThroughOuter(LinkMode mode, bool innerFirst)
    {
        // Arrange: base/alias links to root, which holds sub
        using var tree = new TestTree();
        tree.Folder("sub");
        var alias = Path.Join(tree.Base, "alias");
        TestTree.CreateFolderLink(alias, tree.Root);
        var inner = Path.Join(alias, "sub");
        string[] given = innerFirst ? [inner, tree.Root] : [tree.Root, inner];

        // Act
        using var roots = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Base, given, mode, false);

        // Assert
        Assert.Equal(given, roots.Roots.Select(root => root.RequestedPath));
        Assert.Equal(innerFirst ? [tree.R("sub"), tree.Root] : [tree.Root, tree.R("sub")], roots.Roots.Select(root => root.RealPath));
        Assert.All(roots.Roots, root => Assert.True(root.IsLocal && !root.IsFile && !root.Handle.IsDisposed));
        Assert.True(roots.HasRaceSafety);
    }

    /// <summary>
    ///     Validates that a file root contains nothing, even of the folder that holds it: a folder root written through
    ///     an alias of that folder is the host's own path, placed without reading the alias below any root and opened by
    ///     path as it was written, and is not nested.
    /// </summary>
    [Fact]
    public void RootSet_Open_FolderRootBesideFileRoot_NotNested()
    {
        // Arrange: base/alias links to root, which holds a.txt and sub; sub is also a folder root
        using var tree = new TestTree();
        tree.Write("a.txt");
        tree.Folder("sub");
        var alias = Path.Join(tree.Base, "alias");
        TestTree.CreateFolderLink(alias, tree.Root);
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var opened = new List<string>();
        primitives.Before = (operation, path) =>
        {
            if (operation == PrimitiveOperation.OpenRoot && path is not null)
            {
                opened.Add(path);
            }
        };

        // Act
        using var roots = RootSet.Open(primitives, tree.Base, [tree.R("a.txt"), Path.Join(alias, "sub")], LinkMode.Block, false);

        // Assert: both roots are outermost, so each was opened by path as written (a nested root never is)
        Assert.Equal(["a.txt", null], roots.Roots.Select(root => root.LeafName));
        Assert.Equal(tree.R("sub"), roots.Roots[1].RealPath);
        Assert.Contains(Path.Join(alias, "sub"), opened);
    }

    /// <summary>
    ///     Validates the single-root exemption: a scope with one root has nothing to place, so a root whose path cannot be
    ///     traced (a folder on its way that cannot be searched, or a link on its way whose target cannot be followed by
    ///     names, here an empty one) is the host's own input and is opened by path as written, and no handle is left open.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="way">How the path cannot be traced: <c>EmptyTarget</c> or <c>UnsearchableFolder</c>.</param>
    [Theory]
    [InlineData(LinkMode.Block, "EmptyTarget")]
    [InlineData(LinkMode.Within, "EmptyTarget")]
    [InlineData(LinkMode.Block, "UnsearchableFolder")]
    [InlineData(LinkMode.Within, "UnsearchableFolder")]
    public void RootSet_Open_SingleRootThroughUntraceablePath_OpenedAsWritten(LinkMode mode, string way)
    {
        // Arrange: base/hop links to outside; the root is hop (empty target) or outside itself (a folder that is denied)
        using var tree = new TestTree();
        var hop = Path.Join(tree.Base, "hop");
        TestTree.CreateFolderLink(hop, tree.Outside);
        var opened = new List<string>();
        var primitives = Untraceable(way, opened, "outside");
        var given = way == "EmptyTarget" ? hop : tree.Outside;

        // Act
        using var roots = RootSet.Open(primitives, tree.Base, [given], mode, false);

        // Assert: opened by path as written, held, and nothing else is open
        Assert.Equal([tree.Outside], roots.Roots.Select(root => root.RealPath));
        Assert.Contains(given, opened);
        Assert.Empty(primitives.Leaked(roots.Roots.Select(root => root.Handle).ToArray()));
    }

    /// <summary>
    ///     Validates that a scope with more than one root refuses a root whose path cannot be traced (a link to a network,
    ///     device, or volume target, here an empty one, an endless loop of links, or a folder that cannot be searched), in
    ///     both contained modes, with a shared ancestor of two roots that is the untraceable part: the refusal is
    ///     <c>InvalidOption</c>, names the first such root as the host wrote it and says to name a path that can be
    ///     traced, and no path below the outer root is ever opened by path (only the file-system root is), nor does the
    ///     placement open any folder below a link it cannot trace.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="way">How the path cannot be traced: <c>EmptyTarget</c>, <c>LinkLoop</c> or <c>UnsearchableFolder</c>.</param>
    [Theory]
    [InlineData(LinkMode.Block, "EmptyTarget")]
    [InlineData(LinkMode.Within, "EmptyTarget")]
    [InlineData(LinkMode.Block, "LinkLoop")]
    [InlineData(LinkMode.Within, "LinkLoop")]
    [InlineData(LinkMode.Block, "UnsearchableFolder")]
    [InlineData(LinkMode.Within, "UnsearchableFolder")]
    public void RootSet_Open_UntraceableSharedAncestorTwoRoots_RefusedBeforeAnyPathBelowIsOpened(LinkMode mode, string way)
    {
        // Arrange: the shared ancestor of both roots is untraceable: base/hop links to outside, which holds a/b (one root
        // inside the other), or outside/anc is a folder that cannot be searched and holds r1 and r2
        using var tree = new TestTree();
        var hop = Path.Join(tree.Base, "hop");
        TestTree.CreateFolderLink(hop, tree.Outside);
        Directory.CreateDirectory(tree.O("a/b"));
        Directory.CreateDirectory(tree.O("anc/r1"));
        Directory.CreateDirectory(tree.O("anc/r2"));
        var opened = new List<string>();
        var primitives = Untraceable(way, opened, "anc");
        string[] given = way == "UnsearchableFolder"
            ? [tree.O("anc/r1"), tree.O("anc/r2")]
            : [Path.Join(hop, "a"), Path.Join(hop, "a", "b")];

        // Act
        var error = Record.Exception(() => RootSet.Open(primitives, tree.Base, given, mode, false));

        // Assert: refused, naming the first root as given and the fix; only the file-system root was opened by path
        var refused = Assert.IsType<PathException>(error);
        Assert.Equal(PathFault.InvalidOption, refused.Fault);
        Assert.Equal(given[0], refused.Input);
        Assert.Contains(given[0], refused.Message);
        Assert.Contains("root 1", refused.Message);
        Assert.Contains("path that can be traced", refused.Message);
        Assert.All(opened, path => Assert.True(path == Path.GetPathRoot(path), $"opened by path: {path}"));
        if (way != "UnsearchableFolder")
        {
            // The link is never opened, so nothing it leads to is
            Assert.DoesNotContain(primitives.OpenedRealPaths, real => real.StartsWith(tree.Outside, StringComparison.OrdinalIgnoreCase));
        }

        Assert.Empty(primitives.Leaked());
    }

    /// <summary>
    ///     Validates that one untraceable root among traceable ones refuses the scope whatever the order: the refusal
    ///     names that root as given (the same root twice is refused as the first of them), and the traceable root is not
    ///     opened by path either, because nothing is opened before every root is placed.
    /// </summary>
    /// <param name="order">Which roots are given: <c>TraceableFirst</c>, <c>UntraceableFirst</c> or <c>Duplicates</c>.</param>
    [Theory]
    [InlineData("TraceableFirst")]
    [InlineData("UntraceableFirst")]
    [InlineData("Duplicates")]
    public void RootSet_Open_UntraceableRootAmongTraceableOnes_RefusedNamingThatRoot(string order)
    {
        // Arrange: base/hop links to outside and cannot be traced; root is an ordinary folder
        using var tree = new TestTree();
        var hop = Path.Join(tree.Base, "hop");
        TestTree.CreateFolderLink(hop, tree.Outside);
        var opened = new List<string>();
        var primitives = Untraceable("EmptyTarget", opened, "hop");
        string[] given = order switch
        {
            "TraceableFirst" => [tree.Root, hop],
            "UntraceableFirst" => [hop, tree.Root],
            _ => [hop, hop],
        };

        // Act
        var error = Record.Exception(() => RootSet.Open(primitives, tree.Base, given, LinkMode.Block, false));

        // Assert
        var refused = Assert.IsType<PathException>(error);
        Assert.Equal(PathFault.InvalidOption, refused.Fault);
        Assert.Equal(hop, refused.Input);
        Assert.Contains($"root {Array.IndexOf(given, hop) + 1} cannot be traced", refused.Message);
        Assert.DoesNotContain(opened, path => path != Path.GetPathRoot(path));
        Assert.Empty(primitives.Leaked());
    }

    /// <summary>
    ///     Validates that a missing root behind an untraceable link is refused as untraceable (the placement cannot tell
    ///     that the name is missing), while a missing root that can be traced is still not found.
    /// </summary>
    [Fact]
    public void RootSet_Open_MissingRootBehindUntraceableLink_RefusedAsUntraceable()
    {
        // Arrange
        using var tree = new TestTree();
        var hop = Path.Join(tree.Base, "hop");
        TestTree.CreateFolderLink(hop, tree.Outside);
        var primitives = Untraceable("EmptyTarget", [], "hop");

        // Act
        var behind = Record.Exception(() => RootSet.Open(primitives, tree.Base, [tree.Root, Path.Join(hop, "missing")], LinkMode.Block, false));
        var traced = Record.Exception(() => RootSet.Open(primitives, tree.Base, [tree.Root, tree.R("missing")], LinkMode.Block, false));

        // Assert
        Assert.Equal(PathFault.InvalidOption, Assert.IsType<PathException>(behind).Fault);
        Assert.Equal(PathFault.NotFound, Assert.IsType<PathException>(traced).Fault);
        Assert.Empty(primitives.Leaked());
    }

    /// <summary>
    ///     Makes primitives under which the name <paramref name="name"/> cannot be traced by names: a link with an empty
    ///     target, a link that leads to itself, or a folder that cannot be searched. Every path opened by path is
    ///     recorded.
    /// </summary>
    /// <param name="way"><c>EmptyTarget</c>, <c>LinkLoop</c> or <c>UnsearchableFolder</c>.</param>
    /// <param name="opened">Receives every path passed to the open by path.</param>
    /// <param name="name">The name of the link (for the link ways, always <c>hop</c>) or of the folder.</param>
    /// <returns>The wrapped primitives.</returns>
    private static FaultInjectingPrimitives Untraceable(string way, List<string> opened, string name)
    {
        var primitives = Recording(opened, []);
        switch (way)
        {
            case "EmptyTarget":
                primitives.MapReadLink = (linkName, target) => linkName == "hop" ? string.Empty : target;
                break;
            case "LinkLoop":
                primitives.MapReadLink = (linkName, target) => linkName == "hop" ? "hop" : target;
                break;
            default:
                primitives.MapOpenChild = (childName, result) =>
                {
                    if (childName != name)
                    {
                        return result;
                    }

                    result.Handle?.Dispose();
                    return new ChildResult(null, ChildStatus.AccessDenied);
                };
                break;
        }

        return primitives;
    }

    /// <summary>
    ///     Validates that a link above the outermost root keeps working, as the host wrote it, with a root inside it:
    ///     with <c>base/tmp</c> a link to <c>base/private/tmp</c> (the macOS <c>/tmp</c> case, also with the target stored
    ///     relative, as macOS stores it) and the roots <c>tmp/a</c> and <c>tmp/a/b</c> in either order, the outer root is
    ///     opened by path as written and the inner one by a contained walk, at both contained levels; nothing else is
    ///     opened by path.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="innerFirst">True to give the inner root before the outer one.</param>
    /// <param name="relativeTarget">True to report the link's target as a relative path.</param>
    [Theory]
    [InlineData(LinkMode.Block, false, false)]
    [InlineData(LinkMode.Block, true, true)]
    [InlineData(LinkMode.Within, false, true)]
    [InlineData(LinkMode.Within, true, false)]
    public void RootSet_Open_LinkAboveTheOuterRoot_OuterAsWrittenInnerByWalk(LinkMode mode, bool innerFirst, bool relativeTarget)
    {
        // Arrange
        using var tree = new TestTree();
        var real = Path.Join(tree.Base, "private", "tmp");
        Directory.CreateDirectory(Path.Join(real, "a", "b"));
        var tmp = Path.Join(tree.Base, "tmp");
        TestTree.CreateFolderLink(tmp, real);
        var opened = new List<string>();
        var primitives = Recording(opened, []);
        if (relativeTarget)
        {
            primitives.MapReadLink = (name, target) => name == "tmp" ? Path.Join("private", "tmp") : target;
        }

        var outer = Path.Join(tmp, "a");
        var inner = Path.Join(tmp, "a", "b");

        // Act
        using var roots = RootSet.Open(primitives, tree.Base, innerFirst ? [inner, outer] : [outer, inner], mode, false);

        // Assert
        Assert.Equal(innerFirst ? [Path.Join(real, "a", "b"), Path.Join(real, "a")] : [Path.Join(real, "a"), Path.Join(real, "a", "b")], roots.Roots.Select(root => root.RealPath));
        Assert.All(opened, path => Assert.True(path == outer || path == Path.GetPathRoot(path), $"opened by path: {path}"));
        Assert.Contains(outer, opened);
    }

    /// <summary>
    ///     Validates that a symbolic link or junction that is the parent of an outermost root keeps working, as the host
    ///     wrote it: with <c>base/home</c> a link to <c>base/real</c> (a home folder reached through a link), the roots
    ///     <c>home/proj</c>, an unrelated root, and a root inside <c>home/proj</c> given through the real path are all
    ///     held, the outer roots opened by path as written; and a link planted below the outer root is still refused
    ///     before it is opened.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [InlineData(LinkMode.Block)]
    [InlineData(LinkMode.Within)]
    public void RootSet_Open_SymlinkedParentOfTheOuterRoot_RootsHeldAndLinkBelowStillRefused(LinkMode mode)
    {
        // Arrange: base/home -> base/real; real/proj holds sub, and vendor, a link to outside
        using var tree = new TestTree();
        var real = Path.Join(tree.Base, "real");
        Directory.CreateDirectory(Path.Join(real, "proj", "sub"));
        TestTree.CreateFolderLink(Path.Join(real, "proj", "vendor"), tree.Outside);
        Directory.CreateDirectory(tree.O("styles"));
        var home = Path.Join(tree.Base, "home");
        TestTree.CreateFolderLink(home, real);
        var opened = new List<string>();
        var primitives = Recording(opened, []);
        var proj = Path.Join(home, "proj");

        // Act
        using var roots = RootSet.Open(primitives, tree.Base, [proj, tree.Root, Path.Join(home, "proj", "sub")], mode, false);
        opened.Clear();
        var refused = Assert.ThrowsAny<Exception>(() => RootSet.Open(primitives, tree.Base, [proj, Path.Join(home, "proj", "vendor", "styles")], mode, false));

        // Assert
        Assert.Equal([Path.Join(real, "proj"), tree.Root, Path.Join(real, "proj", "sub")], roots.Roots.Select(root => root.RealPath));
        Assert.IsType<PathAccessException>(refused);
        Assert.All(opened, path => Assert.True(path == proj || path == Path.GetPathRoot(path), $"opened by path: {path}"));
    }

    /// <summary>
    ///     Validates that a root whose walk by names ends in another folder than the one the open by path reached (a link
    ///     on its way was retargeted between the placement and the open) is refused as changed, and no handle is left
    ///     open.
    /// </summary>
    [Fact]
    public void RootSet_Open_RootPathRetargetedAfterPlacing_RefusedChanged()
    {
        // Arrange: base/hop links to outside; just before the root is opened by path, it is retargeted to base/other
        using var tree = new TestTree();
        var hop = Path.Join(tree.Base, "hop");
        TestTree.CreateFolderLink(hop, tree.Outside);
        Directory.CreateDirectory(Path.Join(tree.Base, "other"));
        var retargeted = false;
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        primitives.Before = (operation, path) =>
        {
            if (operation == PrimitiveOperation.OpenRoot && path == hop && !retargeted)
            {
                retargeted = true;
                Directory.Delete(hop);
                TestTree.CreateFolderLink(hop, Path.Join(tree.Base, "other"));
            }
        };

        // Act
        var error = Assert.Throws<PathAccessException>(() =>
        {
            using var roots = RootSet.Open(primitives, tree.Base, [tree.Root, hop], LinkMode.Block, false);
        });

        // Assert
        Assert.True(retargeted);
        Assert.Equal(PathFault.Changed, error.Fault);
        Assert.Equal(hop, error.Input);
        Assert.Empty(primitives.Leaked());
    }

    /// <summary>
    ///     Wraps the real primitives and records every path opened by path (<c>OpenRoot</c>) and every link read, so a test
    ///     can prove which paths the creation of a root set opened.
    /// </summary>
    /// <param name="opened">Receives every path passed to the open by path.</param>
    /// <param name="linksRead">Receives the name of every link read.</param>
    /// <returns>The wrapped primitives.</returns>
    private static FaultInjectingPrimitives Recording(List<string> opened, List<string> linksRead)
    {
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        primitives.Before = (operation, argument) =>
        {
            if (operation == PrimitiveOperation.OpenRoot && argument is not null)
            {
                opened.Add(argument);
            }
            else if (operation == PrimitiveOperation.ReadLink && argument is not null)
            {
                linksRead.Add(argument);
            }
        };
        return primitives;
    }

    /// <summary>
    ///     Validates that a root inside another root is never opened by path (decision C13): with a link below the outer
    ///     root on the way to the inner root, whichever order the roots are given in, the only paths opened by path are the
    ///     file-system root the walks start from and the outer root as the host wrote it; the link is never opened, never
    ///     followed, and at Block never read, and nothing it leads to is opened.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="innerFirst">True to give the inner root before the outer one.</param>
    [Theory]
    [InlineData(LinkMode.Block, false)]
    [InlineData(LinkMode.Block, true)]
    [InlineData(LinkMode.Within, false)]
    [InlineData(LinkMode.Within, true)]
    public void RootSet_Open_NestedRootBelowALink_NeverOpenedByPath(LinkMode mode, bool innerFirst)
    {
        // Arrange: root/vendor is a link to outside, which holds the folder styles, and the file f.txt
        using var tree = new TestTree();
        tree.FolderLink("vendor", tree.Outside);
        Directory.CreateDirectory(tree.O("styles"));
        File.WriteAllText(tree.O("f.txt"), "outside");
        var opened = new List<string>();
        var linksRead = new List<string>();
        var primitives = Recording(opened, linksRead);

        foreach (var inner in new[] { tree.R("vendor/styles"), tree.R("vendor/f.txt"), tree.R("vendor/missing/deeper") })
        {
            opened.Clear();
            linksRead.Clear();

            // Act
            var error = Record.Exception(
                () => RootSet.Open(primitives, tree.Base, innerFirst ? [inner, tree.Root] : [tree.Root, inner], mode, false));

            // Assert: refused, and the open by path never saw the inner root or the link on its way
            var fault = error switch
            {
                PathAccessException access => access.Fault,
                PathException path => path.Fault,
                _ => throw new Xunit.Sdk.XunitException($"the root set was not refused: {error?.GetType().Name ?? "no exception"}"),
            };
            Assert.Contains(fault, new[] { PathFault.LinkRefused, PathFault.OutsideRoots, PathFault.NotFound });
            Assert.All(opened, path => Assert.True(path == tree.Root || path == Path.GetPathRoot(path), $"opened by path: {path}"));
            Assert.DoesNotContain("vendor", linksRead.Where(_ => mode == LinkMode.Block));
            if (mode == LinkMode.Block)
            {
                Assert.DoesNotContain(primitives.OpenedRealPaths, real => real.StartsWith(tree.Outside, StringComparison.OrdinalIgnoreCase));
            }

            Assert.Empty(primitives.Leaked());
        }
    }

    /// <summary>
    ///     Validates that a root written through an alias of an outer root, with a link planted below the outer root, is
    ///     still never opened by path: only the alias (the host's own path to the outer root) and the file-system root
    ///     are, in both orders.
    /// </summary>
    /// <param name="innerFirst">True to give the inner root before the outer one.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RootSet_Open_NestedRootBelowALinkAndOuterAlias_OnlyTheOuterIsOpenedByPath(bool innerFirst)
    {
        // Arrange: base/alias links to root; root/vendor links to outside; the inner root is written by root's real path
        using var tree = new TestTree();
        tree.FolderLink("vendor", tree.Outside);
        Directory.CreateDirectory(tree.O("styles"));
        var alias = Path.Join(tree.Base, "alias");
        TestTree.CreateFolderLink(alias, tree.Root);
        var inner = tree.R("vendor/styles");
        var opened = new List<string>();
        var primitives = Recording(opened, []);

        // Act
        var error = Assert.Throws<PathAccessException>(
            () => RootSet.Open(primitives, tree.Base, innerFirst ? [inner, alias] : [alias, inner], LinkMode.Block, false));

        // Assert
        Assert.Equal(PathFault.LinkRefused, error.Fault);
        Assert.All(opened, path => Assert.True(path == alias || path == Path.GetPathRoot(path), $"opened by path: {path}"));
        Assert.DoesNotContain(primitives.OpenedRealPaths, real => real.StartsWith(tree.Outside, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Validates that a nested root without a link is reached by a walk too: it is held, but the only paths opened by
    ///     path are the outer root and the file-system root, whichever order the roots are given in.
    /// </summary>
    /// <param name="innerFirst">True to give the inner root before the outer one.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RootSet_Open_NestedRootWithoutLink_ReachedByAWalkNotByPath(bool innerFirst)
    {
        // Arrange
        using var tree = new TestTree();
        tree.Folder("sub/inner");
        tree.Write("sub/a.txt");
        var opened = new List<string>();
        var primitives = Recording(opened, []);
        string[] given = innerFirst
            ? [tree.R("sub/inner"), tree.R("sub/a.txt"), tree.Root]
            : [tree.Root, tree.R("sub/inner"), tree.R("sub/a.txt")];

        // Act
        using var roots = RootSet.Open(primitives, tree.Base, given, LinkMode.Block, false);

        // Assert
        Assert.Equal(3, roots.Roots.Count);
        Assert.Equal(["a.txt"], roots.Roots.Select(root => root.LeafName).OfType<string>());
        Assert.Equal(2, roots.Roots.Count(root => !root.IsFile));
        Assert.All(opened, path => Assert.True(path == tree.Root || path == Path.GetPathRoot(path), $"opened by path: {path}"));
    }

    /// <summary>
    ///     Validates that a link below an outer root that names another machine is never contacted, and that a root which
    ///     is itself such a link is refused when the scope has more than one root: the placement cannot trace a link to a
    ///     network target (the form Windows stores for a link to a share), so the scope is refused with
    ///     <c>InvalidOption</c> naming that root before anything but the file-system root is opened by path; a single
    ///     root that is such a link is the host's own input and is opened as written; and a root below an outer root
    ///     through such a link is stopped by the outer root's walk (the placement finds the outer root as a container, so
    ///     nothing is untraceable) and refused at both contained levels with only the outer root opened by path. Windows
    ///     only: no other platform stores such a target.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [InlineData(LinkMode.Block)]
    [InlineData(LinkMode.Within)]
    public void RootSet_Open_LinkToANetworkShare_NeverOpenedByPath(LinkMode mode)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a link to a share is stored as a network target on Windows only");

        // Arrange: base/hop and root/vendor are links, both read as a link to \\attacker\share
        using var tree = new TestTree();
        var hop = Path.Join(tree.Base, "hop");
        TestTree.CreateFolderLink(hop, tree.Outside);
        tree.FolderLink("vendor", tree.Outside);
        var opened = new List<string>();
        var primitives = Recording(opened, []);
        primitives.MapReadLink = (_, target) => target is null ? null : @"\??\UNC\attacker\share\x";

        // Act
        var outer = Record.Exception(() => RootSet.Open(primitives, tree.Base, [tree.Root, hop], mode, false));
        var openedForOuter = opened.ToList();
        opened.Clear();
        using var single = RootSet.Open(primitives, tree.Base, [hop], mode, false);
        var openedForSingle = opened.ToList();
        opened.Clear();
        var nested = Record.Exception(() => RootSet.Open(primitives, tree.Base, [tree.Root, tree.R("vendor/styles")], mode, false));

        // Assert: the root that is such a link is refused with more than one root, and nothing but the file-system root
        // was opened by path; alone, it is opened as written; below an outer root nothing but the file-system root and
        // the outer root was opened by path, and the link was refused
        var refused = Assert.IsType<PathException>(outer);
        Assert.Equal(PathFault.InvalidOption, refused.Fault);
        Assert.Equal(hop, refused.Input);
        Assert.All(openedForOuter, path => Assert.True(path == Path.GetPathRoot(path), $"opened by path: {path}"));
        Assert.Contains(hop, openedForSingle);
        Assert.Single(single.Roots);
        Assert.IsType<PathAccessException>(nested);
        Assert.All(opened, path => Assert.True(path == tree.Root || path == Path.GetPathRoot(path), $"opened by path: {path}"));
        Assert.Empty(primitives.Leaked(single.Roots.Select(root => root.Handle).ToArray()));
    }
}
