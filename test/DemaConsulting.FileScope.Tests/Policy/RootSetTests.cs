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
    ///     Validates that a root that is a regular file is held as the file's handle plus its parent folder's handle and
    ///     name, with the real path and identity captured, and that both handles are closed on disposal.
    /// </summary>
    [Fact]
    public void RootSet_Open_FileRoot_HoldsFileAndParentUntilDispose()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();

        // Act
        var roots = RootSet.Open(primitives, tree.Root, ["README.md"], LinkMode.Block, false);
        var root = roots.Roots[0];
        var file = root.Handle;
        var parent = root.ParentHandle!;
        var heldBefore = !file.IsDisposed && !parent.IsDisposed;
        roots.Dispose();

        // Assert
        Assert.True(heldBefore);
        Assert.True(root.IsFile);
        Assert.Equal("README.md", root.LeafName);
        Assert.Equal(tree.R("README.md"), root.RealPath);
        Assert.Equal(tree.R("README.md"), root.RequestedPath);
        Assert.NotNull(root.Identity);
        Assert.True(root.IsLocal);
        Assert.True(roots.HasRaceSafety);
        Assert.True(file.IsDisposed);
        Assert.True(parent.IsDisposed);
    }

    /// <summary>
    ///     Validates that a folder root still holds only its folder handle (no parent, no leaf, not a file root).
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
        Assert.Null(roots.Roots[0].ParentHandle);
        Assert.Null(roots.Roots[0].LeafName);
    }

    /// <summary>
    ///     Validates that a file root written as a link is followed once, at creation, and the target's real path and
    ///     name are captured; both spellings keep naming that one file.
    /// </summary>
    [Fact]
    public void RootSet_Open_FileRootThroughLink_CapturesTargetAsRealPath()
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
        Assert.Equal("real.txt", root.LeafName);
        Assert.Equal(tree.R("alias.txt"), root.RequestedPath);
        Assert.Equal(tree.R("real.txt"), root.RealPath);
        Assert.NotNull(roots.RootFor(FsPath.Resolve(tree.Root, "alias.txt", roots.Rules)));
        Assert.NotNull(roots.RootFor(FsPath.Resolve(tree.Root, "real.txt", roots.Rules)));
    }

    /// <summary>
    ///     Validates that a file root whose name in its folder turns out to be another file while the root is opened is
    ///     refused with Changed and leaves no handle open.
    /// </summary>
    [Fact]
    public void RootSet_Open_FileRootLeafIdentityMismatch_ThrowsChanged()
    {
        // Arrange: the confirmation of the name in the parent sees another file
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Write("other.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapOpenChild = (name, result) =>
            {
                if (name != "README.md")
                {
                    return result;
                }

                result.Handle?.Dispose();
                return new ChildResult(platform.OpenRoot(tree.R("other.txt")), ChildStatus.Opened);
            },
        };

        // Act
        var thrown = Assert.Throws<PathException>(() => RootSet.Open(primitives, tree.Root, ["README.md"], LinkMode.Block, false));

        // Assert
        Assert.Equal(PathFault.Changed, thrown.Fault);
        Assert.Empty(primitives.Leaked());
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
        Assert.Empty(exact.Value.Relative);
        Assert.NotNull(dotted);
        Assert.Equal(tree.IgnoresCase(), variant is not null);
        Assert.Multiple(forms.Select(form => (Action)(() =>
            Assert.Null(roots.RootFor(FsPath.Resolve(tree.Root, form, roots.Rules))))).ToArray());
    }

    /// <summary>
    ///     Validates that a file root nested in a folder root is chosen for its own path (the deepest root), while every
    ///     other path of the folder keeps the folder root.
    /// </summary>
    [Fact]
    public void RootSet_RootFor_FileRootInsideFolderRoot_DeepestWins()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Write("other.txt");
        using var roots = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, [".", "README.md"], LinkMode.Block, false);

        // Act
        var file = roots.RootFor(FsPath.Resolve(tree.Root, "README.md", roots.Rules));
        var other = roots.RootFor(FsPath.Resolve(tree.Root, "other.txt", roots.Rules));

        // Assert
        Assert.True(file!.Value.Root.IsFile);
        Assert.Empty(file.Value.Relative);
        Assert.False(other!.Value.Root.IsFile);
        Assert.Equal(["other.txt"], other.Value.Relative);
    }

    /// <summary>
    ///     Validates that the real-path lookup matches a file root only by the exact real path of the file, and that the
    ///     folder-only lookup ignores file roots.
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
        Assert.Null(roots.FolderRootForRealPath(tree.R("README.md")));
    }

    /// <summary>
    ///     Validates that the folder-only lookup returns the folder root even where a file root names the same path.
    /// </summary>
    [Fact]
    public void RootSet_FolderRootForRealPath_IgnoresFileRoots()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        using var roots = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, [".", "README.md"], LinkMode.Block, false);

        // Act
        var any = roots.RootForRealPath(tree.R("README.md"));
        var folder = roots.FolderRootForRealPath(tree.R("README.md"));

        // Assert
        Assert.True(any!.IsFile);
        Assert.False(folder!.IsFile);
    }

    /// <summary>
    ///     Validates that a file root is never counted as a held root that a contained walk may cross a mount into, while
    ///     a folder root still is.
    /// </summary>
    [Fact]
    public void RootSet_IsRoot_FileRoot_NotCountedForMountCrossing()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        using var fileOnly = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, ["README.md"], LinkMode.Block, false);
        using var folder = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, ["."], LinkMode.Block, false);

        // Act / Assert
        Assert.False(fileOnly.IsRoot(fileOnly.Roots[0].Identity!.Value));
        Assert.True(folder.IsRoot(folder.Roots[0].Identity!.Value));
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
