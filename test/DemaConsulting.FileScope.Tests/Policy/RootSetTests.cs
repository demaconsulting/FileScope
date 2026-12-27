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
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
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
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        primitives.Existing.UnionWith(["/a", "/alias"]);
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
        var posix = new ScriptedPrimitives { Rules = PathRules.Posix };
        posix.Existing.Add("/a");
        posix.Facts["/b"] = ScriptedPrimitives.Folder with { Locality = FileSystemLocality.Unknown };
        posix.Facts["/share"] = ScriptedPrimitives.Folder with { Locality = FileSystemLocality.Network };
        var windows = new ScriptedPrimitives { Rules = PathRules.Windows };
        windows.Existing.UnionWith([@"C:\root", @"\\server\share", @"\\server\share\"]);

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
        // Arrange: /a and /a/mnt are roots with their own identities
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        primitives.Facts["/a"] = ScriptedPrimitives.Folder with { Identity = new FileIdentity(1, 10) };
        primitives.Facts["/a/mnt"] = ScriptedPrimitives.Folder with { Identity = new FileIdentity(2, 20) };

        // Act
        using var roots = RootSet.Open(primitives, "/a", ["/a", "/a/mnt"], LinkMode.Within, false);

        // Assert
        Assert.Equal([new FileIdentity(1, 10), new FileIdentity(2, 20)], roots.Roots.Select(root => root.Identity!.Value));
        Assert.True(roots.IsRoot(new FileIdentity(2, 20)));
        Assert.True(roots.IsRoot(new FileIdentity(1, 10)));
        Assert.False(roots.IsRoot(new FileIdentity(2, 21)));
    }
}
