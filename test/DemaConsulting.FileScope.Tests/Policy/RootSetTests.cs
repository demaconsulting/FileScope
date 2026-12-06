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
        LinkFactory.CreateFolderLink(Path.Join(tree.Base, "alias"), tree.Root);

        // Act
        using var roots = RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Base, ["alias"], LinkMode.Block, false);

        // Assert: the requested spelling is kept, the real path is the link's target
        Assert.Equal(Path.Join(tree.Base, "alias"), roots.Roots[0].RequestedPath);
        Assert.Equal(tree.Root, roots.Roots[0].RealPath);
        Assert.True(roots.IsContained);
        Assert.True(roots.HasRaceSafety);
    }

    /// <summary>
    ///     Validates that a missing root and a root that is a file are refused with NotFound.
    /// </summary>
    [Fact]
    public void RootSet_Open_MissingOrFileRoot_ThrowsNotFound()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("file.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();

        // Act / Assert
        Assert.Equal(PathFault.NotFound, Assert.Throws<PathException>(() => RootSet.Open(primitives, tree.Root, ["missing"], LinkMode.Within, false)).Fault);
        Assert.Equal(PathFault.NotFound, Assert.Throws<PathException>(() => RootSet.Open(primitives, tree.Root, ["file.txt"], LinkMode.Within, false)).Fault);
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
