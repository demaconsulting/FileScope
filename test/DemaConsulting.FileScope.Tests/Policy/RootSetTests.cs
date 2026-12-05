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
        var roots = RootSet.Open(primitives, tree.Base, ["root"], LinkMode.Within, false);
        var handle = roots.Roots[0].Handle;
        using var follow = RootSet.Open(primitives, tree.Base, [], LinkMode.Follow, false);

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
    ///     Validates that a contained root set is refused on primitives without race-safe reads.
    /// </summary>
    [Fact]
    public void RootSet_Open_NoRaceSafety_ThrowsUnsupported()
    {
        // Arrange
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix, Capabilities = PrimitiveCapabilities.None };
        primitives.Existing.Add("/r");

        // Act / Assert: refused in both contained modes; the follow mode needs no race safety
        Assert.Equal(PathFault.Unsupported, Assert.Throws<PathException>(() => RootSet.Open(primitives, "/", ["/r"], LinkMode.Block, false)).Fault);
        Assert.Equal(PathFault.Unsupported, Assert.Throws<PathException>(() => RootSet.Open(primitives, "/", ["/r"], LinkMode.Within, false)).Fault);
        using var follow = RootSet.Open(primitives, "/", [], LinkMode.Follow, false);
        Assert.True(follow.HasRaceSafety);
    }

    /// <summary>
    ///     Validates that a contained root set is refused on primitives that cannot report the real path of a handle,
    ///     because containment of an opened entry could not be verified, unless reduced guarantees are accepted.
    /// </summary>
    [Fact]
    public void RootSet_Open_NoHandleRealPath_FailsClosedUnlessReduced()
    {
        // Arrange: every other race-safe read operation is available
        using var tree = new TestTree();
        var primitives = new ScriptedPrimitives
        {
            Capabilities = PrimitiveCapabilities.NoFollowOpen | PrimitiveCapabilities.HandleIdentity |
                           PrimitiveCapabilities.HandleEnumeration,
        };

        // Act
        var error = Assert.Throws<PathException>(() => RootSet.Open(primitives, tree.Base, [tree.Root], LinkMode.Within, false));
        using var accepted = RootSet.Open(primitives, tree.Base, [tree.Root], LinkMode.Within, acceptReducedGuarantees: true);

        // Assert
        Assert.Equal(PathFault.Unsupported, error.Fault);
        Assert.False(accepted.HasRaceSafety);
        Assert.Same(ManagedPrimitives.Instance, accepted.Primitives);
    }

    /// <summary>
    ///     Validates that the explicit opt-in accepts reduced guarantees by switching to the managed primitives.
    /// </summary>
    [Fact]
    public void RootSet_Open_AcceptReducedGuarantees_UsesManagedWithoutRaceSafety()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = new ScriptedPrimitives { Capabilities = PrimitiveCapabilities.None };

        // Act
        using var roots = RootSet.Open(primitives, tree.Base, ["root"], LinkMode.Block, acceptReducedGuarantees: true);

        // Assert
        Assert.Same(ManagedPrimitives.Instance, roots.Primitives);
        Assert.False(roots.HasRaceSafety);
        Assert.True(roots.IsContained);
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
}
