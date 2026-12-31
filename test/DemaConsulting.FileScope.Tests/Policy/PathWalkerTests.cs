namespace DemaConsulting.FileScope.Tests.Policy;

/// <summary>
///     Unit tests of the PathWalker unit: walking written paths from held roots under each link mode, over every
///     primitives implementation (the platform implementation with its kernel fast path, the same implementation forced
///     to walk component by component, and the managed implementation).
/// </summary>
public class PathWalkerTests
{
    /// <summary>
    ///     Validates that a plain file under the root is read in every mode.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_PlainFile_ReadInEveryMode()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("sub/f.txt");

        // Act / Assert
        ExpectEveryRow(tree, LinkMode.Follow, "sub/f.txt", "read:INSIDE");
        ExpectEveryRow(tree, LinkMode.Within, "sub/f.txt", "read:INSIDE");
        ExpectEveryRow(tree, LinkMode.Block, "sub/f.txt", "read:INSIDE");
    }

    /// <summary>
    ///     Validates that a folder link to the outside is refused in block mode (as a link) and in within mode (as
    ///     outside the roots), and followed in the follow mode.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FolderLinkToOutside_RefusedWhenContained()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("escape", tree.Outside);

        // Act / Assert
        ExpectEveryRow(tree, LinkMode.Block, "escape/f.txt", "refused:LinkRefused");
        ExpectEveryRow(tree, LinkMode.Within, "escape/f.txt", "refused:OutsideRoots");
        ExpectEveryRow(tree, LinkMode.Follow, "escape/f.txt", "read:SECRET");
    }

    /// <summary>
    ///     Validates that a Within refusal of a link that leads outside the roots names the link of the caller's own text
    ///     in its message (never the link's target), by the hint only: the decision's LinkPath stays null.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FolderLinkToOutsideAtWithin_MessageNamesLinkNotTarget()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("escape", tree.Outside);
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var result = scope.Walker.TryOpen("escape/f.txt", OpenIntent.ReadFile);

        // Assert
        Assert.Equal(PathFault.OutsideRoots, result.Decision.Fault);
        Assert.Null(result.Decision.LinkPath);
        Assert.Contains("'escape'", result.Decision.Message);
        Assert.Contains("leads outside the allowed roots", result.Decision.Message);
        Assert.DoesNotContain(tree.Outside, result.Decision.Message);
    }

    /// <summary>
    ///     Validates that a folder link (absolute target) to a folder inside the root is walked in within mode and
    ///     refused in block mode.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FolderLinkInside_WithinFollowsBlockRefuses()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.FolderLink("alias", tree.R("real"));

        // Act / Assert
        ExpectEveryRow(tree, LinkMode.Within, "alias/f.txt", "read:INSIDE");
        ExpectEveryRow(tree, LinkMode.Block, "alias/f.txt", "refused:LinkRefused");
    }

    /// <summary>
    ///     Validates that an absolute target is walked by names and lands under a root by the identity of the folder it
    ///     stands in, with every native primitive set: a target spelled through an alias of the root lands under the
    ///     root, a target that is the root itself lands with no name left, a sibling whose name starts with the root's
    ///     name and the outside folder land nowhere (OutsideRoots), and Block refuses the link.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_AbsoluteTargetThroughAliasOrSibling_LandsByIdentityNotText()
    {
        // Arrange: alias-of-root links to the root; root/via-* name root/real, the root, root2, and outside
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        var alias = Path.Join(tree.Base, "alias-of-root");
        var sibling = tree.Root + "2";
        Directory.CreateDirectory(sibling);
        File.WriteAllText(Path.Join(sibling, "f.txt"), TestTree.Secret);
        TestTree.CreateFolderLinkToLink(alias, tree.Root);
        TestTree.CreateFolderLinkToLink(tree.R("via-alias"), Path.Join(alias, "real"));
        TestTree.CreateFolderLinkToLink(tree.R("via-root"), tree.Root);
        TestTree.CreateFolderLinkToLink(tree.R("via-sibling"), sibling);
        TestTree.CreateFolderLinkToLink(tree.R("via-outside"), tree.Outside);

        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            using var within = tree.Open(LinkMode.Within, primitives, fast);
            using var block = tree.Open(LinkMode.Block, primitives, fast);

            // Act
            var outcomes = new[]
            {
                within.Outcome("via-alias/f.txt"),
                within.Outcome("via-root/real/f.txt"),
                within.Outcome("via-sibling/f.txt"),
                within.Outcome("via-outside/f.txt"),
                block.Outcome("via-alias/f.txt"),
            };

            // Assert
            Assert.True(
                outcomes.SequenceEqual(["read:INSIDE", "read:INSIDE", "refused:OutsideRoots", "refused:OutsideRoots", "refused:LinkRefused"]),
                $"{name}: {string.Join(", ", outcomes)}");
        }
    }

    /// <summary>
    ///     Validates that a link at the final name of a change (reported by the primitives, so no privilege is needed)
    ///     whose absolute target is spelled through an alias of the root resolves to the target's folder and name under
    ///     the root, and one whose target is the sibling that starts with the root's name is refused with OutsideRoots,
    ///     with no handle left open.
    /// </summary>
    [Fact]
    public void PathWalker_ResolveParent_AbsoluteTargetThroughAliasOrSibling_LandsByIdentityNotText()
    {
        // Arrange: root/latest and root/other are plain files that the primitives report as links
        using var tree = new TestTree();
        tree.Write("real/t.txt");
        tree.Write("latest");
        tree.Write("other");
        var alias = Path.Join(tree.Base, "alias-of-root");
        var sibling = tree.Root + "2";
        Directory.CreateDirectory(sibling);
        File.WriteAllText(Path.Join(sibling, "t.txt"), TestTree.Secret);
        TestTree.CreateFolderLinkToLink(alias, tree.Root);
        var stored = new Dictionary<string, string>
        {
            ["latest"] = Path.Join(alias, "real", "t.txt"),
            ["other"] = Path.Join(sibling, "t.txt"),
        };
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapStatChild = (name, metadata) => stored.ContainsKey(name) && metadata is not null ? metadata with { Kind = EntryKind.Link } : metadata,
            MapReadLink = (name, target) => stored.TryGetValue(name, out var text) ? text : target,
        };
        using var scope = tree.Open(LinkMode.Within, primitives, useKernelFastPath: false);
        var root = scope.Roots.Roots[0];

        // Act
        var viaAlias = scope.Walker.ResolveParent(root, ["latest"], "latest");
        var viaSibling = scope.Walker.ResolveParent(root, ["other"], "other");

        // Assert
        Assert.True(viaAlias.Decision.IsAllowed);
        Assert.Equal("t.txt", viaAlias.Name);
        Assert.Same(root, viaAlias.Root);
        Assert.Equal(tree.R("real"), primitives.GetRealPath(viaAlias.Folder!));
        Assert.Equal(PathFault.OutsideRoots, viaSibling.Decision.Fault);
        Assert.Null(viaSibling.Folder);
        Assert.Single(primitives.Leaked(root.Handle));
        viaAlias.Folder!.Dispose();
        Assert.Empty(primitives.Leaked(root.Handle));
    }

    /// <summary>
    ///     Validates that relative symbolic link targets are walked from the link's folder, and refused when they climb
    ///     out of the root.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_RelativeSymbolicLinks_InsideReadEscapeRefused()
    {
        // Arrange: in/to-file -> ../real/f.txt (inside), in/up -> ../../outside (escape)
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.SymbolicLink("in/to-file", "../real/f.txt".Replace('/', Path.DirectorySeparatorChar));
        tree.SymbolicLink("in/up", "../../outside".Replace('/', Path.DirectorySeparatorChar), folder: true);

        // Act / Assert
        ExpectEveryRow(tree, LinkMode.Within, "in/to-file", "read:INSIDE");
        ExpectEveryRow(tree, LinkMode.Within, "in/up/f.txt", "refused:OutsideRoots");
        ExpectEveryRow(tree, LinkMode.Block, "in/to-file", "refused:LinkRefused");
    }

    /// <summary>
    ///     Validates that '..' segments that climb above the root are refused before any I/O.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_DotDotAboveRoot_RefusedOutsideRoots()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("sub/f.txt");

        // Act / Assert
        ExpectEveryRow(tree, LinkMode.Within, "../outside/f.txt", "refused:OutsideRoots");
        ExpectEveryRow(tree, LinkMode.Block, "sub/../../outside/f.txt", "refused:OutsideRoots");
        ExpectEveryRow(tree, LinkMode.Block, "sub/../sub/f.txt", "read:INSIDE");
    }

    /// <summary>
    ///     Validates that a link loop is refused with LinkRefused after the link budget, in within mode.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_LinkLoop_RefusedAfterBudget()
    {
        // Arrange: a -> b and b -> a
        using var tree = new TestTree();
        tree.FolderLink("a", tree.R("b"));
        tree.FolderLink("b", tree.R("a"));

        // Act / Assert: the native rows decide; the managed row may report the loop as not found
        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            using var scope = tree.Open(LinkMode.Within, primitives, fast);
            Assert.True(scope.Outcome("a/f.txt") == "refused:LinkRefused", name);
        }
    }

    /// <summary>
    ///     Validates that a link loop refused after the link budget in the within mode names the first link the walk met,
    ///     a written component.
    /// </summary>
    [Fact]
    public void PathWalker_Resolve_WithinModeLinkLoop_LinkPathIsFirstLink()
    {
        // Arrange: a -> b and b -> a
        using var tree = new TestTree();
        tree.FolderLink("a", tree.R("b"));
        tree.FolderLink("b", tree.R("a"));

        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            using var scope = tree.Open(LinkMode.Within, primitives, fast);

            // Act
            var decision = scope.Walker.TryOpen("a/f.txt", OpenIntent.ReadFile).Decision;

            // Assert
            Assert.True(decision.Fault == PathFault.LinkRefused, name);
            Assert.True(decision.LinkPath == "a", name);
            Assert.StartsWith("Path 'a/f.txt' passes through the symbolic link or junction 'a' that the scope refuses; remove the link loop", decision.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///     Validates that a link refused in the block mode is named by the caller's own text through it, for a relative
    ///     path, a path with '.' and '..' segments, and a fully qualified path, with and without the kernel fast path
    ///     (whose refusal is walked again to find the link), and that the throwing form carries the same link path.
    /// </summary>
    [Fact]
    public void PathWalker_Resolve_BlockModeLinkInPath_LinkPathIsWrittenPrefix()
    {
        // Arrange: root/docs/shared is a link to root/real, which holds a.md
        using var tree = new TestTree();
        tree.Write("real/a.md");
        tree.Folder("docs");
        tree.FolderLink("docs/shared", tree.R("real"));
        var absolute = tree.R("docs/shared/a.md");
        var cases = new (string Input, string LinkPath)[]
        {
            ("docs/shared/a.md", "docs/shared"),
            ("./docs/../docs/shared/a.md", "./docs/../docs/shared"),
            ("docs/shared", "docs/shared"),
            (absolute, absolute[..^"/a.md".Length]),
        };

        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            using var scope = tree.Open(LinkMode.Block, primitives, fast);
            foreach (var (input, linkPath) in cases)
            {
                // Act
                var decision = scope.Walker.TryOpen(input, OpenIntent.Facts).Decision;
                var thrown = Assert.Throws<PathAccessException>(() => scope.Walker.Open(input, OpenIntent.Facts));

                // Assert
                var label = $"{name}: {input}";
                Assert.Equal(PathFault.LinkRefused, decision.Fault);
                Assert.True(linkPath == decision.LinkPath, label);
                Assert.StartsWith(input, decision.Input, StringComparison.Ordinal);
                Assert.Equal(linkPath, thrown.LinkPath);
                Assert.Equal(decision.Message, thrown.Message);
            }
        }
    }

    /// <summary>
    ///     Validates that a refused link to the outside is named by the caller's text only: the decision's link path and
    ///     message never contain the link's target.
    /// </summary>
    [Fact]
    public void PathWalker_Resolve_LinkToOutside_LinkPathNeverNamesTarget()
    {
        // Arrange: root/out is a link to the outside folder
        using var tree = new TestTree();
        tree.FolderLink("out", tree.Outside);

        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            using var scope = tree.Open(LinkMode.Block, primitives, fast);

            // Act
            var decision = scope.Walker.TryOpen("out/secret.txt", OpenIntent.ReadFile).Decision;

            // Assert
            Assert.True(decision.Fault == PathFault.LinkRefused, name);
            Assert.True(decision.LinkPath == "out", name);
            Assert.DoesNotContain(tree.Outside, decision.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("outside", decision.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    ///     Validates that a link the kernel fast path refused, but that is replaced by a folder before the walk that names
    ///     it, is still refused with LinkRefused and the message without a link path (Linux and macOS, where the fast
    ///     path exists; deterministic race injection).
    /// </summary>
    [Fact]
    public void PathWalker_Resolve_KernelRefusalLinkRemovedBeforeWalkAgain_LinkRefusedWithoutLinkPath()
    {
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipUnless((platform.Capabilities & PrimitiveCapabilities.KernelResolve) != 0, "no kernel fast path on this platform");

        // Arrange: root/docs/shared is a link; right after the fast path refuses it, it becomes a real folder
        using var tree = new TestTree();
        tree.Write("real/a.md");
        tree.Folder("docs");
        tree.FolderLink("docs/shared", tree.R("real"));
        var primitives = new FaultInjectingPrimitives(platform);
        var replaced = false;
        primitives.After = (operation, _) =>
        {
            if (operation == PrimitiveOperation.KernelResolve && !replaced)
            {
                replaced = true;
                File.Delete(tree.R("docs/shared"));
                tree.Write("docs/shared/a.md");
            }
        };
        using var scope = tree.Open(LinkMode.Block, primitives, useKernelFastPath: true);

        // Act
        var decision = scope.Walker.TryOpen("docs/shared/a.md", OpenIntent.ReadFile).Decision;

        // Assert
        Assert.True(replaced);
        Assert.Equal(PathFault.LinkRefused, decision.Fault);
        Assert.Null(decision.LinkPath);
        Assert.StartsWith("Path 'docs/shared/a.md' passes through a symbolic link or junction that the scope refuses;", decision.Message, StringComparison.Ordinal);
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that a path the kernel fast path refused for a link is still refused with LinkRefused, without a link
    ///     path, when the walk that would name the link fails because the operating system denies a folder on the way in
    ///     between (Linux and macOS, where the fast path exists; deterministic fault injection).
    /// </summary>
    [Fact]
    public void PathWalker_Resolve_KernelRefusalWalkAgainDenied_LinkRefusedWithoutLinkPath()
    {
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipUnless((platform.Capabilities & PrimitiveCapabilities.KernelResolve) != 0, "no kernel fast path on this platform");

        // Arrange: root/docs/shared is a link; once the fast path refused it, opening root/docs is denied
        using var tree = new TestTree();
        tree.Write("real/a.md");
        tree.Folder("docs");
        tree.FolderLink("docs/shared", tree.R("real"));
        var primitives = new FaultInjectingPrimitives(platform);
        var refused = false;
        primitives.After = (operation, _) => refused |= operation == PrimitiveOperation.KernelResolve;
        primitives.MapOpenChild = (name, result) =>
        {
            if (!refused || name != "docs")
            {
                return result;
            }

            result.Handle?.Dispose();
            return new ChildResult(null, ChildStatus.AccessDenied);
        };
        using var scope = tree.Open(LinkMode.Block, primitives, useKernelFastPath: true);

        // Act
        var decision = scope.Walker.TryOpen("docs/shared/a.md", OpenIntent.ReadFile).Decision;

        // Assert
        Assert.True(refused);
        Assert.Equal(PathFault.LinkRefused, decision.Fault);
        Assert.Null(decision.LinkPath);
        Assert.StartsWith("Path 'docs/shared/a.md' passes through a symbolic link or junction that the scope refuses;", decision.Message, StringComparison.Ordinal);
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that a link above the written path (the base folder is reached through a link inside the root) is
    ///     refused in the block mode without a link path, because the caller wrote no text for it.
    /// </summary>
    [Fact]
    public void PathWalker_Resolve_LinkAboveWrittenPath_LinkPathNull()
    {
        // Arrange: root/l is a link to root/real; the base folder is root/l/sub
        using var tree = new TestTree();
        tree.Write("real/sub/f.txt");
        tree.FolderLink("l", tree.R("real"));
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            using var roots = RootSet.Open(platform, tree.R("l/sub"), [tree.Root], LinkMode.Block, false);
            var walker = new PathWalker(roots, new AccessEvaluator(roots, allowHardLinks: false), fast);

            // Act
            var decision = walker.TryOpen("f.txt", OpenIntent.ReadFile).Decision;

            // Assert
            Assert.True(decision.Fault == PathFault.LinkRefused, name);
            Assert.True(decision.LinkPath is null, name);
        }
    }

    /// <summary>
    ///     Validates that a link opened as a child of a held folder is refused naming the child's path as the link.
    /// </summary>
    [Fact]
    public void PathWalker_OpenChild_Link_LinkPathIsChildPath()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("link", tree.Outside);
        using var scope = tree.Open(LinkMode.Within);
        var root = scope.Roots.Roots[0];

        // Act
        var (status, result) = scope.Walker.OpenChild(root.Handle, root, ["link"], "link", OpenIntent.Facts, "out/link");

        // Assert
        Assert.Equal(ChildStatus.Link, status);
        Assert.Equal(PathFault.LinkRefused, result.Decision.Fault);
        Assert.Equal("out/link", result.Decision.LinkPath);
        Assert.StartsWith("Path 'out/link' is a symbolic link or junction that the scope refuses;", result.Decision.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates that missing entries are refused with NotFound and that a folder read as a file is refused with
    ///     NotRegularFile.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_MissingAndWrongKind_Refused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("sub/f.txt");

        // Act / Assert
        ExpectEveryRow(tree, LinkMode.Block, "sub/missing.txt", "refused:NotFound");
        ExpectEveryRow(tree, LinkMode.Within, "missing/f.txt", "refused:NotFound");
        ExpectEveryRow(tree, LinkMode.Within, "sub/f.txt/x", "refused:NotFound");
        ExpectEveryRow(tree, LinkMode.Block, "sub", "refused:NotRegularFile");
        ExpectEveryRow(tree, LinkMode.Follow, "sub", "refused:NotRegularFile");
        ExpectEveryRow(tree, LinkMode.Follow, "missing/f.txt", "refused:NotFound");
        ExpectEveryRow(tree, LinkMode.Follow, "sub/missing.txt", "refused:NotFound");
    }

    /// <summary>
    ///     Validates that a hard link to an outside file is refused in the contained modes unless explicitly allowed.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_HardLinkToOutside_RefusedUnlessAllowed()
    {
        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hard.txt", tree.O("secret.txt"));

        // Act / Assert: link counts come from the native primitives
        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            using var within = tree.Open(LinkMode.Within, primitives, fast);
            using var block = tree.Open(LinkMode.Block, primitives, fast);
            using var allowing = tree.Open(LinkMode.Within, primitives, fast, allowHardLinks: true);
            Assert.True(within.Outcome("hard.txt") == "refused:HardLinkRefused", name);
            Assert.True(block.Outcome("hard.txt") == "refused:HardLinkRefused", name);
            Assert.True(allowing.Outcome("hard.txt") == "read:SECRET", name);

            // A query of its facts (metadata and existence) is refused the same way
            Assert.True(within.Walker.TryOpen("hard.txt", OpenIntent.Facts).Decision.Fault == PathFault.HardLinkRefused, name);
            Assert.True(block.Walker.TryOpen("hard.txt", OpenIntent.Facts).Decision.Fault == PathFault.HardLinkRefused, name);
            var allowed = allowing.Walker.TryOpen("hard.txt", OpenIntent.Facts);
            allowed.Handle?.Dispose();
            Assert.True(allowed.Decision.IsAllowed, name);
        }
    }

    /// <summary>
    ///     Validates that the root itself opens as a folder and that the returned handle is owned by the caller.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_RootFolder_ReopenedForCaller()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var result = scope.Walker.TryOpen(".", OpenIntent.ReadFolder);

        // Assert: a separate handle, so closing it leaves the held root open
        Assert.True(result.Decision.IsAllowed);
        Assert.NotSame(scope.Roots.Roots[0].Handle, result.Handle);
        result.Handle!.Dispose();
        Assert.False(scope.Roots.Roots[0].Handle.IsDisposed);
        Assert.Equal(EntryKind.Folder, result.Facts!.Kind);
    }

    /// <summary>
    ///     Validates that refused walks close every handle they opened.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_Refusals_LeakNoHandles()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("sub/f.txt");
        tree.FolderLink("sub/escape", tree.Outside);
        tree.HardLink("sub/hard.txt", tree.O("secret.txt"));
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());

        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var fast in new[] { true, false })
            {
                using var scope = tree.Open(mode, primitives, fast);

                // Act
                var outcomes = new[] { "sub/escape/f.txt", "sub/hard.txt", "sub/missing", "sub" }.Select(scope.Outcome).ToList();

                // Assert
                Assert.All(outcomes, outcome => Assert.StartsWith("refused:", outcome, StringComparison.Ordinal));
                Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that resolving the folder and final name of a change that is not a link returns the folder held open
    ///     (a reopened root handle when the name is directly below the root) and the name, whether or not the name exists,
    ///     in both contained modes, and that the caller owns exactly that one handle.
    /// </summary>
    [Fact]
    public void PathWalker_ResolveParent_FileMissingAndRegular_ReturnsFolderAndName()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a/b/file.txt");
            tree.Write("top.txt");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            using var scope = tree.Open(mode, primitives);
            var root = scope.Roots.Roots[0];

            // Act
            var nested = scope.Walker.ResolveParent(root, ["a", "b", "file.txt"], "a/b/file.txt");
            var missing = scope.Walker.ResolveParent(root, ["a", "b", "missing.txt"], "a/b/missing.txt");
            var top = scope.Walker.ResolveParent(root, ["top.txt"], "top.txt");
            var leaked = primitives.Leaked(root.Handle);

            // Assert
            Assert.True(nested.Decision.IsAllowed, mode.ToString());
            Assert.Equal("file.txt", nested.Name);
            Assert.Same(root, nested.Root);
            Assert.Equal(tree.R("a/b"), primitives.GetRealPath(nested.Folder!));
            Assert.Equal("missing.txt", missing.Name);
            Assert.Equal(tree.R("a/b"), primitives.GetRealPath(missing.Folder!));
            Assert.Equal("top.txt", top.Name);
            Assert.Equal(tree.Root, primitives.GetRealPath(top.Folder!));
            Assert.NotSame(root.Handle, top.Folder);
            Assert.Equal(3, leaked.Count);
            nested.Folder!.Dispose();
            missing.Folder!.Dispose();
            top.Folder!.Dispose();
            Assert.Empty(primitives.Leaked(root.Handle));
        }
    }

    /// <summary>
    ///     Validates that at Within a link at the final name is resolved from held handles and the loop ends at the name
    ///     that is not a link: a chain of three links, a relative link whose '..' pops a held folder, and an absolute
    ///     link that lands under the root, each return the target's folder and name under the root, and every handle but the
    ///     returned folder is closed.
    /// </summary>
    [Fact]
    public void PathWalker_ResolveParent_LinkChainRelativeAndAbsoluteAndDotDot_ResolvedFromHeldHandles()
    {
        // Arrange: a -> b -> c -> real/t.txt (absolute); deep/x/up -> ../../real/t.txt (relative with ..)
        using var tree = new TestTree();
        tree.Write("real/t.txt");
        tree.Folder("deep/x");
        tree.SymbolicLink("c", tree.R("real/t.txt"));
        tree.SymbolicLink("b", tree.R("c"));
        tree.SymbolicLink("a", tree.R("b"));
        tree.SymbolicLink("deep/x/up", "../../real/t.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Within, primitives, useKernelFastPath: false);
        var root = scope.Roots.Roots[0];

        // Act
        var chain = scope.Walker.ResolveParent(root, ["a"], "a");
        var relative = scope.Walker.ResolveParent(root, ["deep", "x", "up"], "deep/x/up");

        // Assert
        Assert.True(chain.Decision.IsAllowed);
        Assert.Equal("t.txt", chain.Name);
        Assert.Equal(tree.R("real"), primitives.GetRealPath(chain.Folder!));
        Assert.Same(root, chain.Root);
        Assert.True(relative.Decision.IsAllowed);
        Assert.Equal("t.txt", relative.Name);
        Assert.Equal(tree.R("real"), primitives.GetRealPath(relative.Folder!));
        Assert.Equal(2, primitives.Leaked(root.Handle).Count);
        chain.Folder!.Dispose();
        relative.Folder!.Dispose();
        Assert.Empty(primitives.Leaked(root.Handle));
    }

    /// <summary>
    ///     Validates the refusals of resolving a link at Within: a link to the outside is OutsideRoots, a link loop is
    ///     LinkRefused after the 40-link budget naming the first link, a link that ends on the root, on '.', or on a
    ///     folder above is NotRegularFile (there is no name left to change), a link through a missing folder is
    ///     NotFound, and no handle is left open and nothing is created.
    /// </summary>
    [Fact]
    public void PathWalker_ResolveParent_LinkToOutsideLoopRootOrMissingFolder_Refused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Folder("sub");
        tree.SymbolicLink("out", tree.O("f.txt"));
        tree.SymbolicLink("x", tree.R("y"));
        tree.SymbolicLink("y", tree.R("x"));
        tree.SymbolicLink("to-root", tree.Root, folder: true);
        tree.SymbolicLink("to-dot", ".", folder: true);
        tree.SymbolicLink("sub/to-up", "..", folder: true);
        tree.SymbolicLink("gone", tree.R("missing/new.txt"));
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Within, primitives);
        var root = scope.Roots.Roots[0];

        // Act
        var outside = scope.Walker.ResolveParent(root, ["out"], "out");
        var loop = scope.Walker.ResolveParent(root, ["x"], "x");
        var toRoot = scope.Walker.ResolveParent(root, ["to-root"], "to-root");
        var toDot = scope.Walker.ResolveParent(root, ["to-dot"], "to-dot");
        var toUp = scope.Walker.ResolveParent(root, ["sub", "to-up"], "sub/to-up");
        var gone = scope.Walker.ResolveParent(root, ["gone"], "gone");
        var empty = scope.Walker.ResolveParent(root, [], ".");

        // Assert
        Assert.Equal(PathFault.OutsideRoots, outside.Decision.Fault);
        Assert.Equal(PathFault.LinkRefused, loop.Decision.Fault);
        Assert.Equal("x", loop.Decision.LinkPath);
        Assert.Equal(PathFault.NotRegularFile, toRoot.Decision.Fault);
        Assert.Equal(PathFault.NotRegularFile, toDot.Decision.Fault);
        Assert.Equal(PathFault.NotRegularFile, toUp.Decision.Fault);
        Assert.Equal(PathFault.NotFound, gone.Decision.Fault);
        Assert.Equal(PathFault.NotRegularFile, empty.Decision.Fault);
        Assert.All(new[] { outside, loop, toRoot, toDot, toUp, gone, empty }, result => Assert.Null(result.Folder));
        Assert.Empty(primitives.Leaked(root.Handle));
        Assert.False(Directory.Exists(tree.R("missing")));
    }

    /// <summary>
    ///     Validates that Block refuses a link at the final name (and a link anywhere on the way) with LinkRefused naming
    ///     the link as written, and that a link to a file of a file root is returned as the file root's folder decided as
    ///     a change, so it is Denied and never returned for writing.
    /// </summary>
    [Fact]
    public void PathWalker_ResolveParent_BlockLinkAndFileRootTarget_RefusedLinkOrDenied()
    {
        // Arrange: root/latest -> root/real.txt; root/via -> the outside file, which is a file root of the second scope
        using var tree = new TestTree();
        tree.Write("real.txt");
        tree.SymbolicLink("latest", tree.R("real.txt"));
        tree.SymbolicLink("via", tree.O("secret.txt"));
        using var block = tree.Open(LinkMode.Block);
        using var within = tree.OpenRoots(LinkMode.Within, [tree.Root, tree.O("secret.txt")]);

        // Act
        var blocked = block.Walker.ResolveParent(block.Roots.Roots[0], ["latest"], "latest");
        var denied = within.Walker.ResolveParent(within.Roots.Roots[0], ["via"], "via");

        // Assert
        Assert.Equal(PathFault.LinkRefused, blocked.Decision.Fault);
        Assert.Equal("latest", blocked.Decision.LinkPath);
        Assert.Null(blocked.Folder);
        Assert.Equal(PathFault.Denied, denied.Decision.Fault);
        Assert.Null(denied.Folder);
    }

    /// <summary>
    ///     Validates that Open throws the refusal's exception and returns the handle when allowed.
    /// </summary>
    [Fact]
    public void PathWalker_Open_RefusalAndSuccess_ThrowOrReturn()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        using var scope = tree.Open(LinkMode.Block);

        // Act / Assert
        Assert.Equal("INSIDE", scope.ReadText("f.txt"));
        Assert.Equal(PathFault.OutsideRoots, Assert.Throws<PathAccessException>(() => scope.Walker.Open("../outside/f.txt", OpenIntent.ReadFile)).Fault);
        Assert.Throws<FileNotFoundException>(() => scope.Walker.Open("missing.txt", OpenIntent.ReadFile));
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => scope.Walker.Open("a\0b", OpenIntent.ReadFile)).Fault);
    }

    /// <summary>
    ///     Validates that a name that keeps flipping between a link and a non-link is refused as changed.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_LinkThatKeepsVanishing_RefusedChanged()
    {
        // Arrange: primitives that classify every child as a link whose target cannot be read
        var primitives = new FlappingPrimitives();
        primitives.Inner.Existing.Add("/root");
        using var roots = RootSet.Open(primitives, "/root", ["/root"], LinkMode.Within, false);
        var walker = new PathWalker(roots, new AccessEvaluator(roots), useKernelFastPath: false);

        // Act
        var result = walker.TryOpen("x", OpenIntent.ReadFile);

        // Assert
        Assert.Equal(PathFault.Changed, result.Decision.Fault);
    }

    /// <summary>
    ///     Validates that a contained open reads the handle's facts and real path, synchronizes the folder of the
    ///     opened name where that name can be removed while open and looks the name up again in that folder (opening it
    ///     without following a link and reading its facts), and reads the facts and real path again, so the decision
    ///     uses the last observation, while the follow mode reads them once.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_ContainedMode_ReadsFactsAroundRealPath()
    {
        // Platforms that pin opened names (Windows) need no synchronization and no second lookup of the name
        var settle = FileSystemPrimitives.ForCurrentPlatform().OpenedNamesPinned ? string.Empty : "SynchronizeFolder,OpenChild,GetInfo,";
        foreach (var (mode, expected) in new[]
                 {
                     (LinkMode.Within, $"GetInfo,GetRealPath,{settle}GetInfo,GetRealPath"),
                     (LinkMode.Block, $"GetInfo,GetRealPath,{settle}GetInfo,GetRealPath"),
                     (LinkMode.Follow, "GetInfo,GetRealPath"),
                 })
        {
            // Arrange: record the fact, real-path, synchronization, and open calls of one read from its first fact
            // reading on, after the scope is created
            using var tree = new TestTree();
            tree.Write("f.txt");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            using var scope = tree.Open(mode, primitives);
            var observed = new List<string>();
            primitives.Before = (operation, _) =>
            {
                if (operation is PrimitiveOperation.GetInfo or PrimitiveOperation.GetRealPath or PrimitiveOperation.SynchronizeFolder ||
                    (operation == PrimitiveOperation.OpenChild && observed.Count > 0))
                {
                    observed.Add(operation.ToString());
                }
            };

            // Act
            var outcome = scope.Outcome("f.txt");

            // Assert
            Assert.Equal("read:INSIDE", outcome);
            Assert.Equal(expected, string.Join(",", observed));
        }
    }

    /// <summary>
    ///     Validates that facts that differ between the observations before and after the real path are refused as
    ///     changed, and that the handle is closed.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FactsChangedAcrossRealPath_RefusedChanged()
    {
        // Arrange: primitives whose link count changes on every fact read, as when a link is added concurrently
        var primitives = new ShiftingFactsPrimitives();
        primitives.Inner.Existing.Add("/root");
        using var roots = RootSet.Open(primitives, "/root", ["/root"], LinkMode.Within, false);
        var walker = new PathWalker(roots, new AccessEvaluator(roots), useKernelFastPath: false);

        // Act
        var result = walker.TryOpen(".", OpenIntent.ReadFolder);

        // Assert
        Assert.Equal(PathFault.Changed, result.Decision.Fault);
        Assert.Null(result.Handle);
        Assert.True(primitives.LastDecided?.IsDisposed, "the refused handle was not closed");
    }

    /// <summary>
    ///     Validates that a file in a folder whose file system is not identified as local (as when FUSE or a network
    ///     file system is mounted on the folder inside the root) is refused with NetworkRefused in both contained modes,
    ///     with and without the kernel fast path.
    /// </summary>
    /// <param name="fast">True to use the kernel fast path where the platform offers one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PathWalker_TryOpen_FolderOnFileSystemNotLocal_RefusedNetworkRefused(bool fast)
    {
        // Arrange: root/mnt and everything below it is on an unknown file system
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform) { MapLocality = Below(tree.R("mnt"), includeFolder: true) };
        using var within = tree.Open(LinkMode.Within, primitives, fast);
        using var block = tree.Open(LinkMode.Block, primitives, fast);

        // Act
        var outcomes = new[] { within.Outcome("mnt/f.txt"), block.Outcome("mnt/f.txt") };

        // Assert
        Assert.All(outcomes, outcome => Assert.Equal("refused:NetworkRefused", outcome));
        Assert.Empty(primitives.Leaked(within.Roots.Roots[0].Handle, block.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that a local file reached through a folder whose file system is not identified as local is
    ///     refused: every folder the walk passes, and every folder of the settled chain, is classified, not only the
    ///     opened entry.
    /// </summary>
    /// <param name="fast">True to use the kernel fast path where the platform offers one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PathWalker_TryOpen_FolderNotLocalFileLocal_RefusedNetworkRefused(bool fast)
    {
        // Arrange: only the folder root/mnt is on an unknown file system; the file below it reports a local one
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) => string.Equals(real, mnt, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Unknown : locality,
        };
        using var within = tree.Open(LinkMode.Within, primitives, fast);
        using var block = tree.Open(LinkMode.Block, primitives, fast);

        // Act
        var outcomes = new[] { within.Outcome("mnt/f.txt"), block.Outcome("mnt/f.txt") };

        // Assert
        Assert.All(outcomes, outcome => Assert.Equal("refused:NetworkRefused", outcome));
    }

    /// <summary>
    ///     Validates that a scope that accepted reduced guarantees reads a file on a file system that is not identified
    ///     as local, inside a root that is.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FolderNotLocalWithReducedGuarantees_Allowed()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        var primitives = new FaultInjectingPrimitives(platform) { MapLocality = Below(tree.R("mnt"), includeFolder: true) };
        using var within = tree.Open(LinkMode.Within, primitives, acceptReducedGuarantees: true);
        using var block = tree.Open(LinkMode.Block, primitives, useKernelFastPath: false, acceptReducedGuarantees: true);

        // Act
        var outcomes = new[] { within.Outcome("mnt/f.txt"), block.Outcome("mnt/f.txt") };

        // Assert
        Assert.All(outcomes, outcome => Assert.Equal("read:INSIDE", outcome));
    }

    /// <summary>
    ///     Validates that, with reduced guarantees accepted, a read that crossed a folder or reached an entry not on a
    ///     known local file system inside a local root is marked as reduced in both contained modes, with and without
    ///     the kernel fast path, while a read that stays on the local file system of the same scope is not marked.
    /// </summary>
    /// <param name="fast">True to use the kernel fast path where the platform offers one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PathWalker_TryOpen_NotLocalWithReducedGuarantees_MarkedReduced(bool fast)
    {
        // Arrange: root/mnt and everything below it, and root/remote.txt, are on an unknown file system
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        tree.Write("remote.txt");
        tree.Write("local.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var below = Below(tree.R("mnt"), includeFolder: true);
        var remote = tree.R("remote.txt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) =>
                string.Equals(real, remote, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Unknown : below(real, locality),
        };
        using var within = tree.Open(LinkMode.Within, primitives, fast, acceptReducedGuarantees: true);
        using var block = tree.Open(LinkMode.Block, primitives, fast, acceptReducedGuarantees: true);

        // Act
        var results = new[] { within, block }
            .SelectMany(scope => new[] { "mnt/f.txt", "remote.txt", "local.txt" }.Select(path => (path, scope.Walker.TryOpen(path, OpenIntent.ReadFile))))
            .ToList();
        foreach (var (_, result) in results)
        {
            result.Handle?.Dispose();
        }

        // Assert: the root is local, so only the operations that met the other file system are marked
        Assert.True(within.Roots.HasRaceSafety);
        Assert.All(results, r => Assert.True(r.Item2.Decision.IsAllowed, r.path));
        Assert.All(results, r => Assert.Equal(r.path != "local.txt", r.Item2.Decision.ReducedGuarantees));
        Assert.Empty(primitives.Leaked(within.Roots.Roots[0].Handle, block.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that every allowed contained read of a scope whose root is not local, or that runs on the name-based
    ///     fallback primitives, is marked as reduced, and that a follow-mode read is never marked.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_RootNotLocalOrFallback_EveryReadMarkedReduced()
    {
        // Arrange: a root on an unknown file system, the managed fallback, and a follow scope
        using var tree = new TestTree();
        tree.Write("f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        var unknown = new FaultInjectingPrimitives(platform) { MapLocality = (_, _) => FileSystemLocality.Unknown };
        using var remoteRoot = tree.Open(LinkMode.Within, unknown, acceptReducedGuarantees: true);
        using var fallback = tree.Open(LinkMode.Block, ManagedPrimitives.Instance);
        using var follow = tree.Open(LinkMode.Follow, unknown);

        // Act
        var decisions = new[] { remoteRoot, fallback, follow }.Select(scope =>
        {
            var result = scope.Walker.TryOpen("f.txt", OpenIntent.ReadFile);
            result.Handle?.Dispose();
            return result.Decision;
        }).ToList();

        // Assert
        Assert.All(decisions, decision => Assert.True(decision.IsAllowed));
        Assert.True(decisions[0].ReducedGuarantees);
        Assert.True(decisions[1].ReducedGuarantees);
        Assert.False(decisions[2].ReducedGuarantees);
    }

    /// <summary>
    ///     Validates on a real mount that procfs, mounted inside the root folder '/', is refused in both contained modes
    ///     with and without the kernel fast path, although '/' itself is a local file system (Linux only).
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_MountedProcFileSystemUnderRoot_RefusedNetworkRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");

        // Arrange: '/' as the root, which must itself be local (not inside an overlay container)
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        using (var slash = platform.OpenRoot("/"))
        {
            Assert.SkipUnless(platform.GetLocality(slash) == FileSystemLocality.Local, "'/' is not on a local file system");
        }

        // Act / Assert
        ExpectRealMount(platform, "proc/version", OpenIntent.ReadFile);
    }

    /// <summary>
    ///     Validates on a real mount that devfs, mounted inside the root folder '/', is refused in both contained modes
    ///     with and without the kernel fast path, although '/' itself is a local file system (macOS only).
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_MountedDevFileSystemUnderRoot_RefusedNetworkRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange: '/' as the root, which must itself be local
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        using (var slash = platform.OpenRoot("/"))
        {
            Assert.SkipUnless(platform.GetLocality(slash) == FileSystemLocality.Local, "'/' is not on a local file system");
        }

        // Act / Assert
        ExpectRealMount(platform, "dev/null", OpenIntent.Facts);
    }

    /// <summary>
    ///     Validates on a real mount that, with reduced guarantees accepted, a read of procfs mounted inside the local root
    ///     folder '/' is allowed only with the reduced marker, although the scope reports race safety (Linux only).
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_MountedProcFileSystemAccepted_MarkedReduced()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");

        // Arrange: '/' as the root, which must itself be local (not inside an overlay container)
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        using (var slash = platform.OpenRoot("/"))
        {
            Assert.SkipUnless(platform.GetLocality(slash) == FileSystemLocality.Local, "'/' is not on a local file system");
        }

        // Act / Assert
        ExpectRealMountMarked(platform, "proc/version", OpenIntent.ReadFile);
    }

    /// <summary>
    ///     Validates on a real mount that, with reduced guarantees accepted, the facts of an entry on devfs mounted inside
    ///     the local root folder '/' are allowed only with the reduced marker (macOS only).
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_MountedDevFileSystemAccepted_MarkedReduced()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange: '/' as the root, which must itself be local
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        using (var slash = platform.OpenRoot("/"))
        {
            Assert.SkipUnless(platform.GetLocality(slash) == FileSystemLocality.Local, "'/' is not on a local file system");
        }

        // Act / Assert
        ExpectRealMountMarked(platform, "dev/null", OpenIntent.Facts);
    }

    /// <summary>
    ///     Validates that a folder and a file opened relative to a held folder are decided on their handles in every mode,
    ///     and a missing name is refused with NotFound.
    /// </summary>
    [Fact]
    public void PathWalker_OpenChild_FolderAndFile_DecidedOnHandle()
    {
        foreach (var mode in new[] { LinkMode.Follow, LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("sub/a.txt");
            using var scope = tree.Open(mode);
            var root = scope.Roots.IsContained ? scope.Roots.Roots[0] : null;
            using var folder = scope.Walker.Open(".", OpenIntent.ReadFolder);

            // Act
            var (folderStatus, sub) = scope.Walker.OpenChild(folder, root, ["sub"], "sub", OpenIntent.ReadFolder, "sub");
            using var subHandle = sub.Handle;
            var (fileStatus, file) = scope.Walker.OpenChild(subHandle!, root, ["sub", "a.txt"], "a.txt", OpenIntent.Facts, "sub/a.txt");
            file.Handle?.Dispose();
            var (missingStatus, missing) = scope.Walker.OpenChild(folder, root, ["none"], "none", OpenIntent.Facts, "none");

            // Assert
            Assert.Equal(ChildStatus.Opened, folderStatus);
            Assert.True(sub.Decision.IsAllowed, mode.ToString());
            Assert.Equal(EntryKind.Folder, sub.Facts!.Kind);
            Assert.Equal(ChildStatus.Opened, fileStatus);
            Assert.True(file.Decision.IsAllowed, mode.ToString());
            Assert.Equal(EntryKind.File, file.Facts!.Kind);
            Assert.Equal(ChildStatus.NotFound, missingStatus);
            Assert.Equal(PathFault.NotFound, missing.Decision.Fault);
        }
    }

    /// <summary>
    ///     Validates that a link opened relative to a held folder is reported as a link and never opened.
    /// </summary>
    [Fact]
    public void PathWalker_OpenChild_Link_ReportedNotOpened()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("link", tree.Outside);
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Within, primitives);
        using var folder = scope.Walker.Open(".", OpenIntent.ReadFolder);

        // Act
        var (status, result) = scope.Walker.OpenChild(folder, scope.Roots.Roots[0], ["link"], "link", OpenIntent.ReadFolder, "link");

        // Assert
        Assert.Equal(ChildStatus.Link, status);
        Assert.Null(result.Handle);
        Assert.Equal(PathFault.LinkRefused, result.Decision.Fault);
        Assert.DoesNotContain(primitives.OpenedRealPaths, path => path == tree.Outside);
    }

    /// <summary>
    ///     Validates that a file with two hard links opened for its facts relative to a held folder is refused in the
    ///     contained modes and allowed in the follow mode.
    /// </summary>
    [Fact]
    public void PathWalker_OpenChild_HardLinkedFileFacts_RefusedInContainedModes()
    {
        foreach (var mode in new[] { LinkMode.Follow, LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.HardLink("hl.txt", tree.O("secret.txt"));
            using var scope = tree.Open(mode);
            var root = scope.Roots.IsContained ? scope.Roots.Roots[0] : null;
            using var folder = scope.Walker.Open(".", OpenIntent.ReadFolder);

            // Act
            var (_, result) = scope.Walker.OpenChild(folder, root, ["hl.txt"], "hl.txt", OpenIntent.Facts, "hl.txt");
            result.Handle?.Dispose();

            // Assert
            Assert.Equal(mode == LinkMode.Follow ? PathFault.None : PathFault.HardLinkRefused, result.Decision.Fault);
        }
    }

    /// <summary>
    ///     Validates that a folder reported as renamed after it was opened (its real path no longer spells its listed name)
    ///     is refused with Changed, not ShortName, in the block mode, and allowed in the within mode, which has no spelling
    ///     check, with no handle leaked.
    /// </summary>
    [Fact]
    public void PathWalker_OpenChild_RenamedAfterOpen_RefusedChanged()
    {
        // Arrange: report 'sub' at the real path of 'moved', as a rename after the open would; the root keeps its path
        using var tree = new TestTree();
        tree.Write("sub/a.txt");
        var sub = tree.R("sub");
        var moved = tree.R("moved");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapRealPath = real => real is not null && PathIdentity.Comparer.Equals(real, sub) ? moved : real,
        };
        using var block = tree.Open(LinkMode.Block, primitives);
        using var within = tree.Open(LinkMode.Within, primitives);

        // Act
        WalkResult blocked;
        WalkResult allowed;
        ChildStatus blockStatus;
        using (var blockFolder = block.Walker.Open(".", OpenIntent.ReadFolder))
        using (var withinFolder = within.Walker.Open(".", OpenIntent.ReadFolder))
        {
            (blockStatus, blocked) = block.Walker.OpenChild(blockFolder, block.Roots.Roots[0], ["sub"], "sub", OpenIntent.ReadFolder, "sub");
            (_, allowed) = within.Walker.OpenChild(withinFolder, within.Roots.Roots[0], ["sub"], "sub", OpenIntent.ReadFolder, "sub");
            allowed.Handle?.Dispose();
        }

        // Assert
        Assert.Equal(ChildStatus.Opened, blockStatus);
        Assert.Equal(PathFault.Changed, blocked.Decision.Fault);
        Assert.Null(blocked.Handle);
        Assert.True(allowed.Decision.IsAllowed);
        Assert.Empty(primitives.Leaked(block.Roots.Roots[0].Handle, within.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that a listed folder whose name has the short-name shape and that is reported as renamed after it
    ///     was opened is still refused with Changed in the block mode, because a name read from a listing is never an
    ///     alias, with no handle leaked.
    /// </summary>
    [Fact]
    public void PathWalker_OpenChild_ListedShortShapedNameRenamed_RefusedChanged()
    {
        // Arrange: report 'ABC~1' at the real path of 'moved', as a rename after the open would
        using var tree = new TestTree();
        tree.Write("ABC~1/a.txt");
        tree.Write("moved/b.txt");
        var shaped = tree.R("ABC~1");
        var moved = tree.R("moved");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapRealPath = real => Remap(real, shaped, moved),
        };
        using var block = tree.Open(LinkMode.Block, primitives);

        // Act
        WalkResult result;
        ChildStatus status;
        using (var folder = block.Walker.Open(".", OpenIntent.ReadFolder))
        {
            (status, result) = block.Walker.OpenChild(folder, block.Roots.Roots[0], ["ABC~1"], "ABC~1", OpenIntent.ReadFolder, "ABC~1");
        }

        // Assert
        Assert.Equal(ChildStatus.Opened, status);
        Assert.Equal(PathFault.Changed, result.Decision.Fault);
        Assert.Null(result.Handle);
        Assert.Empty(primitives.Leaked(block.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that a child name the caller wrote (not read from a listing), shaped as a short-name alias and whose
    ///     opened folder is another name, is refused with ShortName in the block mode, as a path walk classifies it, with
    ///     no handle leaked, on every operating system (the alias is simulated by reporting the real path of the
    ///     long-named folder).
    /// </summary>
    [Fact]
    public void PathWalker_OpenChild_WrittenAliasShapedName_RefusedShortName()
    {
        // Arrange: report the folder literally named 'ALIAS~1' at the real path of 'LongFolderName'
        using var tree = new TestTree();
        tree.Write("ALIAS~1/a.txt");
        tree.Write("LongFolderName/a.txt");
        var shaped = tree.R("ALIAS~1");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapRealPath = real => Remap(real, shaped, tree.R("LongFolderName")),
        };
        using var block = tree.Open(LinkMode.Block, primitives);

        // Act
        WalkResult result;
        ChildStatus status;
        using (var folder = block.Walker.Open(".", OpenIntent.ReadFolder))
        {
            (status, result) = block.Walker.OpenChild(
                folder, block.Roots.Roots[0], ["ALIAS~1"], "ALIAS~1", OpenIntent.ReadFolder, "ALIAS~1", requestedFromListing: false);
        }

        // Assert
        Assert.Equal(ChildStatus.Opened, status);
        Assert.Equal(PathFault.ShortName, result.Decision.Fault);
        Assert.Null(result.Handle);
        Assert.Empty(primitives.Leaked(block.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that a folder reported as renamed after the path walk opened it (the leaf, or a folder above it)
    ///     is refused with Changed in the block mode, with no handle leaked, and allowed in the within mode, which has no
    ///     spelling check, with and without the kernel fast path.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FolderRenamedAfterOpen_RefusedChanged()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            // Arrange: report 'sub/inner' (then 'sub') at the real path of 'moved', as a rename after the open would
            using var tree = new TestTree();
            tree.Write("sub/inner/a.txt");
            tree.Write("moved/b.txt");
            var leaf = tree.R("sub/inner");
            var ancestor = tree.R("sub");
            var moved = tree.R("moved");
            var leafRenamed = new FaultInjectingPrimitives(platform) { MapRealPath = real => Remap(real, leaf, moved) };
            var ancestorRenamed = new FaultInjectingPrimitives(platform) { MapRealPath = real => Remap(real, ancestor, moved) };
            using var leafBlock = tree.Open(LinkMode.Block, leafRenamed, fast);
            using var ancestorBlock = tree.Open(LinkMode.Block, ancestorRenamed, fast);
            using var leafWithin = tree.Open(LinkMode.Within, leafRenamed, fast);

            // Act
            var leafResult = leafBlock.Walker.TryOpen("sub/inner", OpenIntent.ReadFolder);
            var ancestorResult = ancestorBlock.Walker.TryOpen("sub/inner", OpenIntent.ReadFolder);
            var withinResult = leafWithin.Walker.TryOpen("sub/inner", OpenIntent.ReadFolder);
            withinResult.Handle?.Dispose();

            // Assert
            Assert.True(leafResult.Decision.Fault == PathFault.Changed, $"{name}: leaf {leafResult.Decision.Fault}");
            Assert.Null(leafResult.Handle);
            Assert.True(ancestorResult.Decision.Fault == PathFault.Changed, $"{name}: ancestor {ancestorResult.Decision.Fault}");
            Assert.Null(ancestorResult.Handle);
            Assert.True(withinResult.Decision.IsAllowed, $"{name}: within {withinResult.Decision.Fault}");
            Assert.Empty(leafRenamed.Leaked(leafBlock.Roots.Roots[0].Handle, leafWithin.Roots.Roots[0].Handle));
            Assert.Empty(ancestorRenamed.Leaked(ancestorBlock.Roots.Roots[0].Handle));
        }
    }

    /// <summary>
    ///     Validates that a path walk whose written segment has the short-name shape and whose opened folder is another
    ///     name is refused with ShortName in the block mode (an alias reached it), with no handle leaked, on every
    ///     operating system (the alias is simulated by reporting the real path of the long-named folder).
    /// </summary>
    [Fact]
    public void PathWalker_Resolve_AliasShapedSegment_RefusedShortName()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            // Arrange: report the folder literally named 'ALIAS~1' at the real path of 'LongFolderName'
            using var tree = new TestTree();
            tree.Write("ALIAS~1/a.txt");
            tree.Write("LongFolderName/a.txt");
            var shaped = tree.R("ALIAS~1");
            var primitives = new FaultInjectingPrimitives(platform)
            {
                MapRealPath = real => Remap(real, shaped, tree.R("LongFolderName")),
            };
            using var scope = tree.Open(LinkMode.Block, primitives, fast);

            // Act: Resolve bypasses the lexical check of the written path, so the spelling check decides
            var result = scope.Walker.Resolve(scope.Roots.Roots[0], ["ALIAS~1"], OpenIntent.ReadFolder, "ALIAS~1");

            // Assert
            Assert.True(result.Decision.Fault == PathFault.ShortName, $"{name}: {result.Decision.Fault}");
            Assert.Null(result.Handle);
            Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
        }
    }

    /// <summary>
    ///     Validates that a real 8.3 short name of a folder, handed to the walk directly, is refused with ShortName in
    ///     the block mode, because the handle's real path spells the long name.
    /// </summary>
    [Fact]
    public void PathWalker_Resolve_RealShortName_RefusedShortName()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "short names");

        // Arrange
        using var tree = new TestTree();
        tree.Write("LongFolderName/f.txt");
        Assert.SkipUnless(Directory.Exists(tree.R("LONGFO~1")), "8.3 short names are disabled");
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            using var scope = tree.Open(LinkMode.Block, platform, fast);

            // Act
            var result = scope.Walker.Resolve(scope.Roots.Roots[0], ["LONGFO~1"], OpenIntent.ReadFolder, "LONGFO~1");

            // Assert
            Assert.True(result.Decision.Fault == PathFault.ShortName, $"{name}: {result.Decision.Fault}");
            Assert.Null(result.Handle);
        }
    }

    /// <summary>
    ///     Validates that a folder not on a known local file system opened relative to a held folder is refused without
    ///     the opt-in and allowed and marked reduced with it.
    /// </summary>
    [Fact]
    public void PathWalker_OpenChild_FolderNotLocal_RefusedOrReduced()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapLocality = Below(tree.R("mnt"), includeFolder: true),
        };
        using var refusing = tree.Open(LinkMode.Within, primitives);
        using var accepting = tree.Open(LinkMode.Within, primitives, acceptReducedGuarantees: true);
        using var refusingFolder = refusing.Walker.Open(".", OpenIntent.ReadFolder);
        using var acceptingFolder = accepting.Walker.Open(".", OpenIntent.ReadFolder);

        // Act
        var (_, refused) = refusing.Walker.OpenChild(refusingFolder, refusing.Roots.Roots[0], ["mnt"], "mnt", OpenIntent.ReadFolder, "mnt");
        var (_, reduced) = accepting.Walker.OpenChild(acceptingFolder, accepting.Roots.Roots[0], ["mnt"], "mnt", OpenIntent.ReadFolder, "mnt");
        reduced.Handle?.Dispose();

        // Assert
        Assert.Equal(PathFault.NetworkRefused, refused.Decision.Fault);
        Assert.True(reduced.Decision.IsAllowed);
        Assert.True(reduced.Decision.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that a file below a folder on another local mount than its parent (as a bind mount of an outside
    ///     folder onto root/mnt) is refused with MountCrossing in both contained modes, with and without the kernel fast
    ///     path, and even when reduced guarantees were accepted; nothing leaks. The mount IDs are injected, so the walk
    ///     (and, after a kernel fast path open, the settled chain) is what detects the crossing.
    /// </summary>
    /// <param name="fast">True to use the kernel fast path where the platform offers one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PathWalker_TryOpen_FolderOnAnotherMount_RefusedMountCrossing(bool fast)
    {
        // Arrange: root/mnt and everything below it is on another (local) mount
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform) { MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("mnt")) };
        var scopes = new[]
        {
            tree.Open(LinkMode.Within, primitives, fast),
            tree.Open(LinkMode.Block, primitives, fast),
            tree.Open(LinkMode.Within, primitives, fast, acceptReducedGuarantees: true),
            tree.Open(LinkMode.Block, primitives, fast, acceptReducedGuarantees: true),
        };

        try
        {
            // Act
            var outcomes = scopes.Select(scope => scope.Outcome("mnt/f.txt")).ToList();
            var walked = new PathWalker(scopes[0].Roots, scopes[0].Walker.Evaluator, useKernelFastPath: false).TryOpen("mnt", OpenIntent.ReadFolder);
            walked.Handle?.Dispose();

            // Assert
            Assert.All(outcomes, outcome => Assert.Equal("refused:MountCrossing", outcome));
            Assert.Equal(PathFault.MountCrossing, walked.Decision.Fault);
            Assert.Empty(primitives.Leaked(scopes.Select(scope => scope.Roots.Roots[0].Handle).ToArray()));
        }
        finally
        {
            foreach (var scope in scopes)
            {
                scope.Dispose();
            }
        }
    }

    /// <summary>
    ///     Validates that a folder on another local mount than the held folder it is opened from is refused with
    ///     MountCrossing in both contained modes, with and without reduced guarantees, and that the refused handle is
    ///     closed; the follow mode opens it.
    /// </summary>
    [Fact]
    public void PathWalker_OpenChild_FolderOnAnotherMount_RefusedMountCrossing()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform) { MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("mnt")) };
        var failures = new List<string>();

        // Act
        foreach (var (mode, accept) in new[] { (LinkMode.Within, false), (LinkMode.Block, false), (LinkMode.Within, true), (LinkMode.Block, true), (LinkMode.Follow, false) })
        {
            using var scope = tree.Open(mode, primitives, acceptReducedGuarantees: accept);
            using var folder = scope.Walker.Open(".", OpenIntent.ReadFolder);
            var root = mode == LinkMode.Follow ? null : scope.Roots.Roots[0];
            var (status, result) = scope.Walker.OpenChild(folder, root, ["mnt"], "mnt", OpenIntent.ReadFolder, "mnt");
            result.Handle?.Dispose();
            var expected = mode == LinkMode.Follow ? PathFault.None : PathFault.MountCrossing;
            if (status != ChildStatus.Opened || result.Decision.Fault != expected || (expected != PathFault.None && result.Handle is not null))
            {
                failures.Add($"{mode}/accept={accept}: {status} {result.Decision.Fault}");
            }
        }

        // Assert
        Assert.True(failures.Count == 0, string.Join("; ", failures));
        Assert.Empty(primitives.Leaked());
    }

    /// <summary>
    ///     Validates that a single file on another local mount than its folder (a file bind mount) is refused with
    ///     MountCrossing when opened as a child and as the final entry of a walk, in both contained modes.
    /// </summary>
    [Fact]
    public void PathWalker_OpenChild_FileOnAnotherMount_RefusedMountCrossing()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform) { MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("f.txt")) };
        var faults = new List<PathFault>();

        // Act
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            using var scope = tree.Open(mode, primitives, useKernelFastPath: false);
            using (var folder = scope.Walker.Open(".", OpenIntent.ReadFolder))
            {
                foreach (var intent in new[] { OpenIntent.ReadFile, OpenIntent.Facts })
                {
                    var (_, child) = scope.Walker.OpenChild(folder, scope.Roots.Roots[0], ["f.txt"], "f.txt", intent, "f.txt");
                    child.Handle?.Dispose();
                    faults.Add(child.Decision.Fault);
                }
            }

            var walked = scope.Walker.TryOpen("f.txt", OpenIntent.ReadFile);
            walked.Handle?.Dispose();
            faults.Add(walked.Decision.Fault);
        }

        // Assert
        Assert.All(faults, fault => Assert.Equal(PathFault.MountCrossing, fault));
        Assert.Empty(primitives.Leaked());
    }

    /// <summary>
    ///     Validates that a folder on another mount than its parent is entered when it is itself a held root, as a child
    ///     of the outer root and by a path, in both contained modes. The root is named outside the other root (the file
    ///     system makes it one object with the name inside: a root that it finds inside another root is opened through it
    ///     and never on another mount).
    /// </summary>
    [Fact]
    public void PathWalker_OpenChild_MountThatIsAHeldRoot_Allowed()
    {
        // Arrange: root/mnt is on another mount, the same file-system object as base/mounted, a root of its own
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        var mounted = Path.Join(tree.Base, "mounted");
        Directory.CreateDirectory(mounted);
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("mnt")),
            MapIdentity = FaultInjectingPrimitives.OneObject(tree.R("mnt"), mounted),
        };
        var outcomes = new List<string>();

        // Act
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            using var roots = RootSet.Open(primitives, tree.Root, [tree.Root, mounted], mode, false);
            var walker = new PathWalker(roots, new AccessEvaluator(roots), useKernelFastPath: false);
            using (var folder = walker.Open(".", OpenIntent.ReadFolder))
            {
                var (_, child) = walker.OpenChild(folder, roots.Roots[0], ["mnt"], "mnt", OpenIntent.ReadFolder, "mnt");
                child.Handle?.Dispose();
                outcomes.Add($"child:{child.Decision.Fault}");
            }

            var read = new TestScope(roots, walker).Outcome("mnt/f.txt");
            outcomes.Add(read);
        }

        // Assert
        Assert.Equal(["child:None", "read:INSIDE", "child:None", "read:INSIDE"], outcomes);
    }

    /// <summary>
    ///     Validates that a mount identifier that cannot be read counts as a crossing (fail closed): an entry whose
    ///     mount is unreadable is refused with MountCrossing in both contained modes, with and without reduced
    ///     guarantees and the kernel fast path, and a held root whose own mount is unreadable is still entered while
    ///     every entry below it is refused; nothing leaks.
    /// </summary>
    /// <param name="fast">True to use the kernel fast path where the platform offers one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PathWalker_TryOpen_MountIdUnreadable_RefusedMountCrossing(bool fast)
    {
        // Arrange: the mount of root/mnt (and, in the first case, of everything below it) cannot be read; base/mounted,
        // the same file-system object as root/mnt, is a root of its own for the second case
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        var mounted = Path.Join(tree.Base, "mounted");
        Directory.CreateDirectory(mounted);
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen((platform.Capabilities & PrimitiveCapabilities.HandleMount) == 0, "the platform reports no mounts");
        var unreadableBelow = new FaultInjectingPrimitives(platform) { MapMountId = NoMountAt(tree.R("mnt"), below: true) };
        var unreadableRoot = new FaultInjectingPrimitives(platform)
        {
            MapMountId = NoMountAt(tree.R("mnt"), below: false),
            MapIdentity = FaultInjectingPrimitives.OneObject(tree.R("mnt"), mounted),
        };
        var scopes = new[]
        {
            tree.Open(LinkMode.Within, unreadableBelow, fast),
            tree.Open(LinkMode.Block, unreadableBelow, fast),
            tree.Open(LinkMode.Within, unreadableBelow, fast, acceptReducedGuarantees: true),
            tree.Open(LinkMode.Block, unreadableBelow, fast, acceptReducedGuarantees: true),
        };
        var entryOutcomes = new List<string>();
        var rootOutcomes = new List<string>();

        try
        {
            // Act: an entry whose mount is unreadable, read by a path and opened as a folder
            foreach (var scope in scopes)
            {
                entryOutcomes.Add(scope.Outcome("mnt/f.txt"));
                var folder = scope.Walker.TryOpen("mnt", OpenIntent.ReadFolder);
                folder.Handle?.Dispose();
                entryOutcomes.Add($"folder:{folder.Decision.Fault}");
            }

            // Act: a held root whose own mount is unreadable, entered as a child and read below. The folders below it are
            // walked name by name: the kernel fast path would open the file below it without ever seeing the injected mount
            foreach (var (mode, accept) in new[] { (LinkMode.Within, false), (LinkMode.Block, false), (LinkMode.Within, true), (LinkMode.Block, true) })
            {
                using var roots = RootSet.Open(unreadableRoot, tree.Root, [tree.Root, mounted], mode, accept);
                var walker = new PathWalker(roots, new AccessEvaluator(roots), useKernelFastPath: false);
                using (var rootFolder = walker.Open(".", OpenIntent.ReadFolder))
                {
                    var (_, child) = walker.OpenChild(rootFolder, roots.Roots[0], ["mnt"], "mnt", OpenIntent.ReadFolder, "mnt");
                    child.Handle?.Dispose();
                    rootOutcomes.Add($"child:{child.Decision.Fault}");
                }

                rootOutcomes.Add(new TestScope(roots, walker).Outcome("mnt/f.txt"));
            }

            // Assert
            Assert.Equal(Enumerable.Repeat(new[] { "refused:MountCrossing", "folder:MountCrossing" }, 4).SelectMany(pair => pair), entryOutcomes);
            Assert.Equal(Enumerable.Repeat(new[] { "child:None", "refused:MountCrossing" }, 4).SelectMany(pair => pair), rootOutcomes);
            Assert.Empty(unreadableBelow.Leaked(scopes.Select(scope => scope.Roots.Roots[0].Handle).ToArray()));
            Assert.Empty(unreadableRoot.Leaked());
        }
        finally
        {
            foreach (var scope in scopes)
            {
                scope.Dispose();
            }
        }
    }

    /// <summary>
    ///     Validates that a crossing onto a mount whose file system is not known to be local is decided by locality
    ///     first: refused with NetworkRefused without the opt-in, and allowed and marked reduced with it, in both
    ///     contained modes, with and without the kernel fast path.
    /// </summary>
    /// <param name="fast">True to use the kernel fast path where the platform offers one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PathWalker_TryOpen_MountNotLocal_RefusedNetworkRefusedFirst(bool fast)
    {
        // Arrange: root/mnt is another mount on an unknown file system
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = Below(tree.R("mnt"), includeFolder: true),
            MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("mnt")),
        };
        var refused = new List<string>();
        var accepted = new List<WalkResult>();

        // Act
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            using (var refusing = tree.Open(mode, primitives, fast))
            {
                refused.Add(refusing.Outcome("mnt/f.txt"));
            }

            using var accepting = tree.Open(mode, primitives, fast, acceptReducedGuarantees: true);
            var result = accepting.Walker.TryOpen("mnt/f.txt", OpenIntent.ReadFile);
            result.Handle?.Dispose();
            accepted.Add(result);
        }

        // Assert
        Assert.All(refused, outcome => Assert.Equal("refused:NetworkRefused", outcome));
        Assert.All(accepted, result => Assert.True(result.Decision.IsAllowed && result.Decision.ReducedGuarantees));
    }

    /// <summary>
    ///     Validates on a real mount that a local file system mounted directly below a local folder (Linux: a tmpfs or
    ///     another local mount below '/', such as '/run'; macOS: an APFS volume below '/System/Volumes', such as 'Data')
    ///     is refused with MountCrossing when that folder is the root, in both contained modes, with and without the
    ///     kernel fast path and reduced guarantees.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_LocalMountUnderRoot_RefusedMountCrossing()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "Linux and macOS only");

        // Arrange
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        var mount = RealMounts.FindLocalMountBelowLocalFolder(platform);
        Assert.SkipWhen(mount is null, "no local mount directly below a local folder");
        var (parent, name) = mount!.Value;
        var failures = new List<string>();

        // Act
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var (fast, accept) in new[] { (true, false), (false, false), (true, true), (false, true) })
            {
                using var roots = RootSet.Open(platform, parent, [parent], mode, accept);
                var result = new PathWalker(roots, new AccessEvaluator(roots), fast).TryOpen(name, OpenIntent.ReadFolder);
                result.Handle?.Dispose();
                if (result.Decision.Fault != PathFault.MountCrossing)
                {
                    failures.Add($"{mode}/fast={fast}/accept={accept}: {(result.Decision.IsAllowed ? "allowed" : result.Decision.Fault)}");
                }
            }
        }

        // Assert
        TestContext.Current.TestOutputHelper?.WriteLine($"mount: {parent} / {name}");
        Assert.True(failures.Count == 0, $"'{parent}' / '{name}' expected MountCrossing but: {string.Join("; ", failures)}");
    }

    /// <summary>
    ///     Validates that a name met in a link target, which the written path never showed to the policy, is checked
    ///     against the native name contract before it is looked up: a target with a component over the limit is refused
    ///     with TooLong in the within mode (the contained mode that reads links), and nothing is opened.
    /// </summary>
    [Fact]
    public void PathWalker_Resolve_LinkTargetWithOverlongSegment_RefusedTooLong()
    {
        // Arrange: root/latest is a plain file that the primitives report as a link to 'sub/<300 x>/t.txt'
        using var tree = new TestTree();
        tree.Write("latest");
        tree.Folder("sub");
        var overlong = new string('x', 300);
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapOpenChild = (name, result) =>
            {
                if (name != "latest")
                {
                    return result;
                }

                result.Handle?.Dispose();
                return new ChildResult(null, ChildStatus.Link);
            },
            MapReadLink = (name, target) => name == "latest" ? "sub/" + overlong + "/t.txt" : target,
        };

        // Act: in the within mode the walk reads the link and walks its target
        using var scope = tree.Open(LinkMode.Within, primitives, useKernelFastPath: false);
        var result = scope.Walker.Resolve(scope.Roots.Roots[0], ["latest"], OpenIntent.ReadFile, "latest");
        result.Handle?.Dispose();

        // Assert: the target's component is refused and nothing below it is opened
        Assert.False(result.Decision.IsAllowed);
        Assert.Equal(PathFault.TooLong, result.Decision.Fault);
    }

    /// <summary>
    ///     Validates that opening a listed child by a name that does not satisfy the native name contract is refused
    ///     with the contract's fault, without opening anything and without a status that a caller would read as a
    ///     vanished name.
    /// </summary>
    [Fact]
    public void PathWalker_OpenChild_NameViolatingContract_RefusedWithFaultAndStatusOpened()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("secrets.txt");
        using var scope = tree.Open(LinkMode.Block, FileSystemPrimitives.ForCurrentPlatform(), useKernelFastPath: false);
        var root = scope.Roots.Roots[0];

        // Act
        var overlong = scope.Walker.OpenChild(root.Handle, root, [], "secrets.txt" + new string('x', 32768), OpenIntent.Facts, "x");
        var slash = scope.Walker.OpenChild(root.Handle, root, [], "a/b", OpenIntent.Facts, "x");
        var ordinary = scope.Walker.OpenChild(root.Handle, root, ["secrets.txt"], "secrets.txt", OpenIntent.Facts, "secrets.txt");
        ordinary.Result.Handle?.Dispose();

        // Assert
        Assert.Equal((ChildStatus.Opened, PathFault.TooLong), (overlong.Status, overlong.Result.Decision.Fault));
        Assert.Equal((ChildStatus.Opened, PathFault.InvalidName), (slash.Status, slash.Result.Decision.Fault));
        Assert.Null(overlong.Result.Handle);
        Assert.True(ordinary.Result.Decision.IsAllowed);
    }

    /// <summary>
    ///     Returns a locality map that marks everything below a folder (and optionally the folder itself) as unknown.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="includeFolder">True to mark the folder itself too.</param>
    /// <returns>The map for <see cref="FaultInjectingPrimitives.MapLocality"/>.</returns>
    private static Func<string?, FileSystemLocality, FileSystemLocality> Below(string folder, bool includeFolder) =>
        (real, locality) =>
            real is not null &&
            ((includeFolder && string.Equals(real, folder, StringComparison.OrdinalIgnoreCase)) ||
             real.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                ? FileSystemLocality.Unknown
                : locality;

    /// <summary>
    ///     Makes the mount identifier of a folder unreadable, as a mount query that fails.
    /// </summary>
    /// <param name="folder">The real path of the folder.</param>
    /// <param name="below">True to make the mount of every entry below the folder unreadable too.</param>
    /// <returns>A mount map for <see cref="FaultInjectingPrimitives.MapMountId"/>.</returns>
    private static Func<string?, ulong?, ulong?> NoMountAt(string folder, bool below) =>
        (real, mount) =>
            real is not null &&
            (string.Equals(real, folder, StringComparison.OrdinalIgnoreCase) ||
             (below && real.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                ? null
                : mount;

    /// <summary>
    ///     Expects a path below the root folder '/' that enters a real mount of a file system that is not local to be
    ///     refused with NetworkRefused in both contained modes, with and without the kernel fast path.
    /// </summary>
    /// <param name="platform">The platform primitives.</param>
    /// <param name="path">The path below '/'.</param>
    /// <param name="intent">The intent.</param>
    private static void ExpectRealMount(IFileSystemPrimitives platform, string path, OpenIntent intent)
    {
        var failures = new List<string>();
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var fast in new[] { true, false })
            {
                using var roots = RootSet.Open(platform, "/", ["/"], mode, false);
                var result = new PathWalker(roots, new AccessEvaluator(roots), fast).TryOpen(path, intent);
                result.Handle?.Dispose();
                if (result.Decision.Fault != PathFault.NetworkRefused)
                {
                    failures.Add($"{mode}/fast={fast}: {(result.Decision.IsAllowed ? "allowed" : result.Decision.Fault)}");
                }
            }
        }

        Assert.True(failures.Count == 0, $"'{path}' expected NetworkRefused but: {string.Join("; ", failures)}");
    }

    /// <summary>
    ///     Expects a path below the root folder '/' that enters a real mount of a file system that is not local to be
    ///     allowed and marked as reduced in both contained modes, with and without the kernel fast path, when reduced
    ///     guarantees are accepted, while the scope itself keeps reporting race safety.
    /// </summary>
    /// <param name="platform">The platform primitives.</param>
    /// <param name="path">The path below '/'.</param>
    /// <param name="intent">The intent.</param>
    private static void ExpectRealMountMarked(IFileSystemPrimitives platform, string path, OpenIntent intent)
    {
        var failures = new List<string>();
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var fast in new[] { true, false })
            {
                using var roots = RootSet.Open(platform, "/", ["/"], mode, acceptReducedGuarantees: true);
                var result = new PathWalker(roots, new AccessEvaluator(roots), fast).TryOpen(path, intent);
                result.Handle?.Dispose();
                if (!roots.HasRaceSafety || !result.Decision.IsAllowed || !result.Decision.ReducedGuarantees)
                {
                    failures.Add($"{mode}/fast={fast}: allowed={result.Decision.IsAllowed} fault={result.Decision.Fault} " +
                                 $"reduced={result.Decision.ReducedGuarantees} raceSafety={roots.HasRaceSafety}");
                }
            }
        }

        Assert.True(failures.Count == 0, $"'{path}' expected an allowed read marked reduced but: {string.Join("; ", failures)}");
    }
    /// <summary>
    ///     Reports a real path below a folder as below another folder, as a rename of the first folder would.
    /// </summary>
    /// <param name="real">The real path the primitives report.</param>
    /// <param name="from">The folder that is reported as renamed.</param>
    /// <param name="to">The folder it is reported as renamed to.</param>
    /// <returns>The remapped real path, or <paramref name="real"/> when it is not at or below <paramref name="from"/>.</returns>
    private static string? Remap(string? real, string from, string to)
    {
        if (real is null)
        {
            return null;
        }

        if (PathIdentity.Comparer.Equals(real, from))
        {
            return to;
        }

        return real.StartsWith(from + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? to + real[from.Length..]
            : real;
    }

    /// <summary>
    ///     Validates that a file root reads exactly its file, written relative, absolute, or with '.' and '..' segments
    ///     that collapse onto it, and that its facts can be queried, in both contained modes over every primitives row.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRoot_ReadAndFacts_Allowed()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        var forms = new[] { "README.md", tree.R("README.md"), "./sub/../README.md", "sub/../README.md" };

        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var (name, primitives, fast) in PrimitiveMatrix.All)
            {
                using var scope = tree.OpenRoots(mode, ["README.md"], primitives, fast);
                foreach (var form in forms)
                {
                    // Act
                    var read = scope.Outcome(form);
                    var facts = scope.Walker.TryOpen(form, OpenIntent.Facts);
                    facts.Handle?.Dispose();

                    // Assert
                    Assert.True(read == "read:ROOT-FILE", $"{name}/{mode} '{form}': {read}");
                    Assert.True(facts.Decision.IsAllowed && facts.Facts!.Kind == EntryKind.File, $"{name}/{mode} '{form}': {facts.Decision}");
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a file root opened as a folder is refused as not found, never reopening or exposing its folder.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRoot_FolderIntent_NotFound()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");

        foreach (var (name, primitives, fast) in PrimitiveMatrix.All)
        {
            using var scope = tree.OpenRoots(LinkMode.Block, ["README.md"], primitives, fast);

            // Act
            var result = scope.Walker.TryOpen("README.md", OpenIntent.ReadFolder);

            // Assert
            Assert.True(result.Decision.Fault == PathFault.NotFound, $"{name}: {result.Decision}");
            Assert.Null(result.Handle);
        }
    }

    /// <summary>
    ///     Validates that every path other than the file root itself is refused without reading anything: siblings, names
    ///     that start with the file's name, the file's folder and the folder above it, traversal forms, and a path below the
    ///     file.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRoot_SiblingPrefixParentTraversalAndChild_Refused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Write("README.md.bak", "CANARY");
        tree.Write("README.mdx", "CANARY");
        tree.Write("other.txt", "CANARY");
        tree.Write("sub/x.txt", "CANARY");
        var outside = new[]
        {
            "other.txt", "README.md.bak", "README.mdx", "README.m", "README", "sub/x.txt", "sub/README.md", ".", "..", "sub",
            "README.md/child", "README.md/../other.txt", "README.md/..", "../root/other.txt", "../README.md", "../outside/f.txt",
            tree.R("other.txt"), tree.Root, tree.Base, tree.O("f.txt"),
        };

        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var (name, primitives, fast) in PrimitiveMatrix.All)
            {
                using var scope = tree.OpenRoots(mode, ["README.md"], primitives, fast);

                // Act / Assert
                foreach (var form in outside)
                {
                    var outcome = scope.Outcome(form);
                    Assert.True(outcome == "refused:OutsideRoots", $"{name}/{mode} '{form}': {outcome}");
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a case variant of the file root follows the platform's identity rule (allowed where case is
    ///     ignored, refused elsewhere), and that a different file whose name differs only by case is never read.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRootCaseVariant_FollowsPlatformRule()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        var ignoresCase = tree.IgnoresCase();
        if (!ignoresCase)
        {
            tree.Write("readme.md", "OTHER-FILE");
        }

        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
            {
                using var scope = tree.OpenRoots(mode, ["README.md"], primitives, fast);

                // Act
                var variant = scope.Outcome("readme.md");
                var exact = scope.Outcome("README.md");

                // Assert
                Assert.True(exact == "read:ROOT-FILE", $"{name}/{mode}: {exact}");
                var expected = ignoresCase ? "read:ROOT-FILE" : "refused:OutsideRoots";
                Assert.True(variant == expected, $"{name}/{mode}: {variant}");
            }
        }
    }

    /// <summary>
    ///     Validates that, on Windows, an 8.3 short name, an alternate data stream, and a trailing dot or space after the
    ///     file root's name are refused before any I/O, so the file never has a second name.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRootShortNameAlternateStreamTrailingDot_RefusedOnWindows()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows name hazards");
        using var tree = new TestTree();
        tree.Write("README.md");
        using var scope = tree.OpenRoots(LinkMode.Block, ["README.md"]);

        // Act
        var shortName = scope.Outcome("README~1.MD");
        var stream = scope.Outcome("README.md:secret");
        var dot = scope.Outcome("README.md.");
        var space = scope.Outcome("README.md ");

        // Assert
        Assert.Equal("refused:ShortName", shortName);
        Assert.Equal("refused:AlternateStream", stream);
        Assert.Equal("refused:InvalidName", dot);
        Assert.Equal("refused:InvalidName", space);
    }

    /// <summary>
    ///     Validates that a file root whose name later holds another regular file refuses what now has the name, for every
    ///     intent that opens a file: the root grants the file it was created with by identity, while a folder root that
    ///     holds the name reads the new file. Also that the same file renamed away and back (the original, held under its
    ///     name again) is still admitted.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRootReplacedByOtherFile_RefusedByIdentity()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("README.md", "ROOT-FILE");
                using var scope = tree.OpenRoots(mode, ["README.md"], primitives, fast);
                using var folder = tree.Open(mode, primitives, fast);
                File.Move(tree.R("README.md"), tree.R("moved.md"));
                File.WriteAllText(tree.R("README.md"), "NEW-FILE");

                // Act
                var replaced = scope.Outcome("README.md");
                var facts = scope.Walker.TryOpen("README.md", OpenIntent.Facts);
                facts.Handle?.Dispose();
                File.Delete(tree.R("README.md"));
                File.Move(tree.R("moved.md"), tree.R("README.md"));
                var restored = scope.Outcome("README.md");

                // Assert
                Assert.True(replaced == "refused:OutsideRoots", $"{name}/{mode}: {replaced}");
                Assert.True(facts.Decision.Fault == PathFault.OutsideRoots && facts.Handle is null, $"{name}/{mode}: {facts.Decision}");
                Assert.True(restored == "read:ROOT-FILE", $"{name}/{mode}: {restored}");
            }
        }
    }

    /// <summary>
    ///     Validates that a file root refuses a different file whose name differs from the file's only by case wherever the
    ///     folder tells them apart, by direct access, and that an absolute link target that lands on it through the root
    ///     is refused too (the walk of a target stops at the root's folder by identity and the entry is then confirmed by
    ///     identity), while the file itself is still read. Skipped where no such folder can be made.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRootDistinctFileDifferingByCase_RefusedDirectAndByTarget()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
            {
                // Arrange: holder/secret is the root, holder/SECRET another file
                using var tree = new TestTree();
                Assert.SkipUnless(tree.MakeCaseSensitive("holder"), "no folder that tells names apart by case can be made here");
                tree.Write("holder/secret", "ROOT-FILE");
                tree.Write("holder/SECRET", "OTHER-FILE");
                using var scope = tree.OpenRoots(mode, ["holder/secret"], primitives, fast);

                // Act
                var file = scope.Outcome("holder/secret");
                var other = scope.Outcome("holder/SECRET");
                var viaRoot = scope.Roots.RootAt(scope.Roots.Roots[0].FolderIdentity, ["SECRET"]);
                var landed = viaRoot is null ? null : scope.Walker.Resolve(viaRoot, ["SECRET"], OpenIntent.ReadFile, "SECRET");
                landed?.Handle?.Dispose();

                // Assert: the other file is refused whether or not the platform's rule for names selects it
                Assert.True(file == "read:ROOT-FILE", $"{name}/{mode}: {file}");
                Assert.True(other == "refused:OutsideRoots", $"{name}/{mode}: {other}");
                Assert.True(landed is null || (landed.Decision.Fault == PathFault.OutsideRoots && landed.Handle is null), $"{name}/{mode}: {landed?.Decision}");
            }
        }
    }

    /// <summary>
    ///     Validates that a file root whose name later holds a folder never opens it, for any intent: a file root only
    ///     yields a regular file, so the folder's entries cannot be reached through it, in both contained modes.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRootReplacedByFolder_NotRegularFileForEveryIntent()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("README.md", "ROOT-FILE");
                using var scope = tree.OpenRoots(mode, ["README.md"], primitives, fast);
                File.Delete(tree.R("README.md"));
                tree.Write("README.md/secret.txt", "CANARY");

                foreach (var intent in new[] { OpenIntent.ReadFile, OpenIntent.ReadFolder, OpenIntent.Facts })
                {
                    // Act
                    var result = scope.Walker.TryOpen("README.md", intent);
                    result.Handle?.Dispose();

                    // Assert
                    Assert.True(result.Decision.Fault == PathFault.NotRegularFile && result.Handle is null, $"{name}/{mode}/{intent}: {result.Decision}");
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a file root whose name later holds a link to an outside file is refused as a link exactly as in
    ///     a folder root: LinkRefused in the block mode, and never the target in the within mode.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRootReplacedBySymlink_LinkRefused()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("README.md", "ROOT-FILE");
                using var scope = tree.OpenRoots(mode, ["README.md"], primitives, fast);
                File.Delete(tree.R("README.md"));
                tree.SymbolicLink("README.md", tree.O("secret.txt"));

                // Act
                var outcome = scope.Outcome("README.md");
                var decision = scope.Walker.TryOpen("README.md", OpenIntent.Facts).Decision;

                // Assert: refused by the caller's own text, never by the target, and never read
                var expected = mode == LinkMode.Block ? "refused:LinkRefused" : "refused:OutsideRoots";
                Assert.True(outcome == expected, $"{name}/{mode}: {outcome}");
                Assert.DoesNotContain("secret", decision.Message, StringComparison.Ordinal);
                if (mode == LinkMode.Block)
                {
                    Assert.Equal("README.md", decision.LinkPath);
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a file root that was removed or renamed away after the scope was created is not found, and that
    ///     its new name is outside the roots.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRootRemovedOrRenamedAway_NotFound()
    {
        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("README.md");
            tree.Write("gone.md");
            using var scope = tree.OpenRoots(LinkMode.Block, ["README.md"], primitives, fast);
            File.Move(tree.R("README.md"), tree.R("moved.md"));

            // Act
            var renamed = scope.Outcome("README.md");
            var newName = scope.Outcome("moved.md");

            // Assert
            Assert.True(renamed == "refused:NotFound", $"{name}: {renamed}");
            Assert.True(newName == "refused:OutsideRoots", $"{name}: {newName}");
        }

        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            using var tree = new TestTree();
            tree.Write("README.md");
            using var scope = tree.OpenRoots(LinkMode.Within, ["README.md"], primitives, fast);
            File.Delete(tree.R("README.md"));

            // Act
            var removed = scope.Outcome("README.md");

            // Assert
            Assert.True(removed == "refused:NotFound", $"{name}: {removed}");
        }
    }

    /// <summary>
    ///     Validates that a root written as a link to a file is refused as a link in the block mode on every access, as a
    ///     link inside a folder root is, and is never followed at creation: the target's own name is outside the roots.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRootGivenAsLink_Block_LinkRefused()
    {
        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            // Arrange: alias.txt -> real.txt; the scope is created through the alias
            using var tree = new TestTree();
            tree.Write("real.txt", "REAL");
            tree.SymbolicLink("alias.txt", tree.R("real.txt"));
            using var scope = tree.OpenRoots(LinkMode.Block, ["alias.txt"], primitives, fast);

            // Act
            var byAlias = scope.Walker.TryOpen("alias.txt", OpenIntent.ReadFile);
            var facts = scope.Walker.TryOpen("alias.txt", OpenIntent.Facts);
            var byReal = scope.Outcome("real.txt");

            // Assert
            Assert.True(byAlias.Decision.Fault == PathFault.LinkRefused && byAlias.Handle is null, $"{name}: {byAlias.Decision}");
            Assert.Equal("alias.txt", byAlias.Decision.LinkPath);
            Assert.True(facts.Decision.Fault == PathFault.LinkRefused, $"{name}: {facts.Decision}");
            Assert.True(byReal == "refused:OutsideRoots", $"{name}: {byReal}");
        }
    }

    /// <summary>
    ///     Validates that, in the within mode, a root written as a link to a file is read when the link resolves to a file
    ///     inside an allowed root (here the file root's own folder as another root), and that retargeting it to the outside
    ///     is refused.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRootGivenAsLink_Within_TargetInsideAnotherRoot_Allowed()
    {
        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            // Arrange: alias.txt -> sub/real.txt, and sub is a folder root
            using var tree = new TestTree();
            tree.Write("sub/real.txt", "REAL");
            tree.SymbolicLink("alias.txt", tree.R("sub/real.txt"));
            using var scope = tree.OpenRoots(LinkMode.Within, ["alias.txt", "sub"], primitives, fast);

            // Act
            var byAlias = scope.Outcome("alias.txt");
            var byReal = scope.Outcome("sub/real.txt");
            File.Delete(tree.R("alias.txt"));
            tree.SymbolicLink("alias.txt", tree.O("secret.txt"));
            var pointedOutside = scope.Outcome("alias.txt");

            // Assert
            Assert.True(byAlias == "read:REAL", $"{name}: {byAlias}");
            Assert.True(byReal == "read:REAL", $"{name}: {byReal}");
            Assert.True(pointedOutside == "refused:OutsideRoots", $"{name}: {pointedOutside}");
        }
    }

    /// <summary>
    ///     Validates that, in the within mode, a root written as a link whose target is outside every root, a relative
    ///     link to a sibling, a link to its own folder, and a link loop are all refused and never read, so a link at a file
    ///     root's name cannot reach any other name in its folder.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRootGivenAsLink_Within_TargetOutsideRoots_Refused()
    {
        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("other.txt", "CANARY");
            tree.SymbolicLink("outside.txt", tree.O("secret.txt"));
            tree.SymbolicLink("sibling.txt", "other.txt");
            tree.SymbolicLink("absolute.txt", tree.R("other.txt"));
            tree.SymbolicLink("up.txt", "../root/other.txt".Replace('/', Path.DirectorySeparatorChar));
            tree.Write("loop.txt");
            using var scope = tree.OpenRoots(LinkMode.Within, ["outside.txt", "sibling.txt", "absolute.txt", "up.txt", "loop.txt"], primitives, fast);
            File.Delete(tree.R("loop.txt"));
            tree.SymbolicLink("loop.txt", "loop.txt");

            // Act / Assert
            foreach (var path in new[] { "outside.txt", "sibling.txt", "absolute.txt", "up.txt", "loop.txt" })
            {
                var outcome = scope.Outcome(path);
                Assert.True(outcome.StartsWith("refused:", StringComparison.Ordinal) && outcome != "refused:NotFound", $"{name} '{path}': {outcome}");
            }
        }
    }

    /// <summary>
    ///     Validates that a file root whose name later holds a link to its own folder (relative '.' or the absolute path)
    ///     never opens that folder, in either contained mode: the folder that holds a file root is not part of its grant.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRootReplacedByLinkToItsFolder_Refused()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("README.md");
                tree.Write("other.txt", "CANARY");
                using var scope = tree.OpenRoots(mode, ["README.md"], primitives, fast);
                File.Delete(tree.R("README.md"));
                tree.SymbolicLink("README.md", ".", folder: true);

                // Act
                var folder = scope.Walker.TryOpen("README.md", OpenIntent.ReadFolder);
                var file = scope.Outcome("README.md");
                var below = scope.Outcome("README.md/other.txt");
                folder.Handle?.Dispose();

                // Assert
                Assert.False(folder.Decision.IsAllowed, $"{name}/{mode}: {folder.Decision}");
                Assert.True(file.StartsWith("refused:", StringComparison.Ordinal), $"{name}/{mode}: {file}");
                Assert.True(below.StartsWith("refused:", StringComparison.Ordinal), $"{name}/{mode}: {below}");
            }
        }
    }

    /// <summary>
    ///     Validates that a file root that has several hard links is refused with HardLinkRefused (for a read and for its
    ///     facts) in both contained modes unless hard links are allowed, exactly as a file in a folder root, and that
    ///     another name of the same file is outside the roots.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRootHardLink_RefusedUnlessAllowHardLinks()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
            {
                // Arrange: README.md and copy.md are two names of one file
                using var tree = new TestTree();
                tree.Write("README.md", "ROOT-FILE");
                tree.HardLink("copy.md", tree.R("README.md"));
                using var refusing = tree.OpenRoots(mode, ["README.md"], primitives, fast);
                using var allowing = tree.OpenRoots(mode, ["README.md"], primitives, fast, allowHardLinks: true);
                using var folder = tree.Open(mode, primitives, fast);

                // Act
                var own = refusing.Outcome("README.md");
                var facts = refusing.Walker.TryOpen("README.md", OpenIntent.Facts);
                facts.Handle?.Dispose();
                var allowed = allowing.Outcome("README.md");
                var other = allowing.Outcome("copy.md");

                // Assert
                Assert.True(own == "refused:HardLinkRefused" && own == folder.Outcome("README.md"), $"{name}/{mode}: {own}");
                Assert.True(facts.Decision.Fault == PathFault.HardLinkRefused, $"{name}/{mode}: {facts.Decision}");
                Assert.True(allowed == "read:ROOT-FILE", $"{name}/{mode}: {allowed}");
                Assert.True(other == "refused:OutsideRoots", $"{name}/{mode}: {other}");
            }
        }
    }

    /// <summary>
    ///     Validates that a link inside a folder root that names the file root by its absolute path is followed in the
    ///     within mode (the target is a root) and refused in the block mode, and that a relative link that climbs out of its
    ///     folder to the file root stays outside the roots.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_LinkInFolderRootToFileRoot_WithinAllowedBlockRefused()
    {
        // Arrange: root/sub is a folder root, root/README.md a file root; sub/abs.md names it absolutely, sub/up.md relatively
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        tree.Write("sub/x.txt");
        tree.SymbolicLink("sub/abs.md", tree.R("README.md"));
        tree.SymbolicLink("sub/up.md", "../README.md".Replace('/', Path.DirectorySeparatorChar));

        foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
        {
            using var within = tree.OpenRoots(LinkMode.Within, ["sub", "README.md"], primitives, fast);
            using var block = tree.OpenRoots(LinkMode.Block, ["sub", "README.md"], primitives, fast);

            // Act
            var absolute = within.Outcome("sub/abs.md");
            var blocked = block.Outcome("sub/abs.md");
            var relative = within.Outcome("sub/up.md");

            // Assert
            Assert.True(absolute == "read:ROOT-FILE", $"{name}: {absolute}");
            Assert.True(blocked == "refused:LinkRefused", $"{name}: {blocked}");
            Assert.True(relative == "refused:OutsideRoots", $"{name}: {relative}");
        }
    }

    /// <summary>
    ///     Validates that a scope with a file root and a folder root keeps the folder root's behavior unchanged: files below
    ///     it are read, a hard link to an outside file is refused, a link to the outside is refused, and a file in the file
    ///     root's folder that is under neither root stays outside.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_MixedRoots_FolderRootBehaviorUnchanged()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        tree.Write("other.txt", "CANARY");
        tree.Write("sub/f.txt");
        tree.HardLink("sub/hl.txt", tree.O("secret.txt"));
        tree.FolderLink("sub/escape", tree.Outside);

        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
            {
                using var scope = tree.OpenRoots(mode, ["README.md", "sub"], primitives, fast);

                // Act
                var file = scope.Outcome("sub/f.txt");
                var rootFile = scope.Outcome("README.md");
                var hard = scope.Outcome("sub/hl.txt");
                var escape = scope.Outcome("sub/escape/f.txt");
                var neither = scope.Outcome("other.txt");

                // Assert
                Assert.True(file == "read:INSIDE", $"{name}/{mode}: {file}");
                Assert.True(rootFile == "read:ROOT-FILE", $"{name}/{mode}: {rootFile}");
                Assert.True(hard == "refused:HardLinkRefused", $"{name}/{mode}: {hard}");
                Assert.True(escape == (mode == LinkMode.Block ? "refused:LinkRefused" : "refused:OutsideRoots"), $"{name}/{mode}: {escape}");
                Assert.True(neither == "refused:OutsideRoots", $"{name}/{mode}: {neither}");
            }
        }
    }

    /// <summary>
    ///     Validates that no walk through a file root lists its folder or opens any name but the file's own: only the
    ///     file's name is ever opened relative to the held folder (never by the kernel fast path), a walk with other
    ///     segments below the file root, or none, is refused without opening anything, and no folder is listed.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRoot_NeverExposesParentFolder()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Write("other.txt", "CANARY");
        var recorder = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.OpenRoots(LinkMode.Within, ["README.md"], recorder, useKernelFastPath: true);
        var opened = new List<string>();
        recorder.Before = (operation, argument) =>
        {
            if (operation is PrimitiveOperation.OpenChild or PrimitiveOperation.KernelResolve or PrimitiveOperation.OpenRoot or PrimitiveOperation.ListNames)
            {
                opened.Add($"{operation}:{argument}");
            }
        };
        var root = scope.Roots.Roots[0];

        // Act
        foreach (var intent in new[] { OpenIntent.ReadFile, OpenIntent.Facts, OpenIntent.ReadFolder, OpenIntent.DeleteFile })
        {
            scope.Walker.TryOpen("README.md", intent).Handle?.Dispose();
            scope.Walker.TryOpen("other.txt", intent).Handle?.Dispose();
            scope.Walker.TryOpen("README.md/..", intent).Handle?.Dispose();
        }

        var below = scope.Walker.Resolve(root, ["other.txt"], OpenIntent.ReadFile, "other.txt");
        below.Handle?.Dispose();
        var belowFolder = scope.Walker.Resolve(root, [], OpenIntent.ReadFolder, "README.md");
        belowFolder.Handle?.Dispose();

        // Assert: the only name ever opened is the file's own, and nothing is listed
        Assert.Equal(PathFault.OutsideRoots, below.Decision.Fault);
        Assert.Equal(PathFault.OutsideRoots, belowFolder.Decision.Fault);
        Assert.NotEmpty(opened);
        Assert.All(opened, entry => Assert.Equal("OpenChild:README.md", entry));
        Assert.Empty(recorder.ListedRealPaths);
    }

    /// <summary>
    ///     Validates that a file root behaves as a folder root under the reduced-guarantee rules: a file on a file system
    ///     not identified as local is refused with NetworkRefused unless the scope accepted reduced guarantees, and is then
    ///     read and marked as reduced, as for the same file under a folder root.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_FileRootAcceptReducedGuarantees_BehavesAsFolderRoot()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var fast in new[] { true, false })
            {
                // Arrange: the file itself reports an unknown file system
                using var tree = new TestTree();
                tree.Write("README.md", "ROOT-FILE");
                var platform = FileSystemPrimitives.ForCurrentPlatform();
                var primitives = new FaultInjectingPrimitives(platform) { MapLocality = Below(tree.R("README.md"), includeFolder: true) };
                using var refusing = tree.OpenRoots(mode, ["README.md"], primitives, fast);
                using var accepting = tree.OpenRoots(mode, ["README.md"], primitives, fast, acceptReducedGuarantees: true);
                using var folderRefusing = tree.Open(mode, primitives, fast);
                using var folderAccepting = tree.Open(mode, primitives, fast, acceptReducedGuarantees: true);

                // Act
                var refused = refusing.Outcome("README.md");
                var folderRefused = folderRefusing.Outcome("README.md");
                var result = accepting.Walker.TryOpen("README.md", OpenIntent.ReadFile);
                result.Handle?.Dispose();
                var folderResult = folderAccepting.Walker.TryOpen("README.md", OpenIntent.ReadFile);
                folderResult.Handle?.Dispose();

                // Assert
                Assert.True(refused == "refused:NetworkRefused" && refused == folderRefused, $"{mode}/{fast}: {refused} vs {folderRefused}");
                Assert.True(result.Decision.IsAllowed && result.Decision.ReducedGuarantees, $"{mode}/{fast}: {result.Decision}");
                Assert.Equal(folderResult.Decision.IsAllowed, result.Decision.IsAllowed);
                Assert.Equal(folderResult.Decision.ReducedGuarantees, result.Decision.ReducedGuarantees);
            }
        }
    }

    /// <summary>
    ///     Validates, with seeded hostile paths (traversal, prefix and case variants, doubled and mixed separators,
    ///     trailing dots, spaces and separators, stream and short-name forms, absolute and relative prefixes), that a file
    ///     root's content is read only when the path is lexically the file itself, and that a canary file in its folder is
    ///     never read.
    /// </summary>
    /// <remarks>
    ///     The repository has no fuzz harness; a seeded pseudo-random generator stands in, so a failure reproduces.
    /// </remarks>
    [Fact]
    public void PathWalker_TryOpen_FileRoot_SeededHostilePaths_AllowedOnlyWhenExactlyTheFile()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        tree.Write("README.md.bak", "CANARY");
        tree.Write("README.mdx", "CANARY");
        tree.Write("other.txt", "CANARY");
        tree.Write("sub/x.txt", "CANARY");
        var random = new Random(51);
        string[] tokens =
        [
            ".", "..", "README.md", "README.md", "README.md", "README.md.bak", "README.mdx", "readme.md", "README.MD", "sub", "other.txt", string.Empty,
            "README.md.", "README.md ", "README.md:s", "README~1.MD", "x", "x.txt", "...",
        ];
        string[] separators = ["/", "//", "/./", "\\", "\\\\", "/../"];
        string[] prefixes = [string.Empty, string.Empty, tree.Root + Path.DirectorySeparatorChar, tree.Base + Path.DirectorySeparatorChar, "./", "../root/"];
        var paths = new List<string>();
        var builder = new System.Text.StringBuilder();
        for (var index = 0; index < 1500; index++)
        {
            builder.Clear().Append(prefixes[random.Next(prefixes.Length)]);
            var count = random.Next(1, 6);
            for (var token = 0; token < count; token++)
            {
                builder.Append(tokens[random.Next(tokens.Length)]);
                if (token < count - 1 || random.Next(4) == 0)
                {
                    builder.Append(separators[random.Next(separators.Length)]);
                }
            }

            paths.Add(builder.ToString());
        }

        var rules = PathRules.Current;
        var expected = FsPath.Resolve(tree.Root, "README.md", rules).Text;
        var read = 0;
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var (name, primitives, fast) in PrimitiveMatrix.Native)
            {
                using var scope = tree.OpenRoots(mode, ["README.md"], primitives, fast);
                foreach (var path in paths)
                {
                    // Act
                    string outcome;
                    try
                    {
                        outcome = scope.Outcome(path);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PathException)
                    {
                        outcome = "refused:" + ex.GetType().Name;
                    }

                    // Assert: content is read only for the file itself, and a canary is never read
                    Assert.True(outcome != "read:CANARY", $"{name}/{mode} '{path}' read a canary");
                    if (outcome == "read:ROOT-FILE")
                    {
                        read++;
                        var resolved = FsPath.Resolve(tree.Root, path, rules).Text;
                        Assert.True(
                            PathIdentity.Comparer.Equals(resolved, expected),
                            $"{name}/{mode} '{path}' read the file but resolves to '{resolved}'");
                    }
                    else
                    {
                        Assert.StartsWith("refused:", outcome, StringComparison.Ordinal);
                    }
                }
            }
        }

        // The generator reaches the file itself, so the oracle is exercised in both directions
        Assert.True(read > 0, "no generated path named the file root");
    }

    /// <summary>
    ///     Validates that the walk refuses an entry whose real path a deny pattern matches, for every intent that opens an
    ///     entry (a read, a folder, a query of the facts), and for everything below a denied folder, while an entry that
    ///     is not denied is opened; the refused handle is closed.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_DeniedRealPath_RefusedAtEveryIntent()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("secrets/a.txt");
            tree.Write("secrets/sub/b.txt");
            tree.Write("SECRETS/z.txt");
            tree.Write("pub/c.txt");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            using var scope = tree.Open(mode, primitives, denyPatterns: ["secrets"]);

            // Act
            var file = scope.Walker.TryOpen("secrets/a.txt", OpenIntent.ReadFile);
            var below = scope.Walker.TryOpen("secrets/sub/b.txt", OpenIntent.Facts);
            var folder = scope.Walker.TryOpen("secrets/sub", OpenIntent.ReadFolder);
            var denied = scope.Walker.TryOpen("SECRETS", OpenIntent.ReadFolder);
            var control = scope.Walker.TryOpen("pub/c.txt", OpenIntent.ReadFile);
            control.Handle?.Dispose();

            // Assert
            var label = mode.ToString();
            foreach (var refused in new[] { file, below, folder, denied })
            {
                Assert.Equal(PathFault.Denied, refused.Decision.Fault);
                Assert.Null(refused.Handle);
            }

            Assert.True(control.Decision.IsAllowed, label);
            Assert.Empty(primitives.Leaked(scope.Roots.Roots.Select(root => root.Handle).ToArray()));
        }
    }

    /// <summary>
    ///     Validates that a child opened from a held folder, as a recursive walk, a conditional deletion, or the proof of a
    ///     folder creation opens it, is decided on the real path of the opened child: a denied child is refused and a
    ///     sibling is opened.
    /// </summary>
    [Fact]
    public void PathWalker_OpenChild_DeniedChild_Refused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/Secret.txt");
        tree.Write("docs/open.txt");
        using var scope = tree.Open(LinkMode.Within, denyPatterns: ["docs/secret.*"]);
        var root = scope.Roots.Roots[0];
        var (folderStatus, docs) = scope.Walker.OpenChild(root.Handle, root, ["docs"], "docs", OpenIntent.ReadFolder, "docs");
        using var docsHandle = docs.Handle!;

        // Act
        var (deniedStatus, denied) = scope.Walker.OpenChild(docsHandle, root, ["docs", "Secret.txt"], "Secret.txt", OpenIntent.Facts, "docs/Secret.txt");
        var (openStatus, open) = scope.Walker.OpenChild(docsHandle, root, ["docs", "open.txt"], "open.txt", OpenIntent.Facts, "docs/open.txt");
        open.Handle?.Dispose();

        // Assert
        Assert.Equal(ChildStatus.Opened, folderStatus);
        Assert.Equal(ChildStatus.Opened, deniedStatus);
        Assert.Equal(PathFault.Denied, denied.Decision.Fault);
        Assert.Null(denied.Handle);
        Assert.Equal(ChildStatus.Opened, openStatus);
        Assert.True(open.Decision.IsAllowed);
    }

    /// <summary>
    ///     Validates that a link whose target is a denied folder is decided on the target's real path at Within, for a
    ///     read of a file below it, of the folder, and of the link itself, and that nothing behind it is opened.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_WithinLinkIntoDenied_Refused()
    {
        // Arrange: root/innocent links to the denied root/secrets
        using var tree = new TestTree();
        tree.Write("secrets/a.txt");
        tree.FolderLink("innocent", tree.R("secrets"));
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Within, primitives, denyPatterns: ["secrets/**"]);

        // Act
        var file = scope.Walker.TryOpen("innocent/a.txt", OpenIntent.ReadFile);
        var folder = scope.Walker.TryOpen("innocent", OpenIntent.ReadFolder);

        // Assert
        Assert.Equal(PathFault.Denied, file.Decision.Fault);
        Assert.Equal(PathFault.Denied, folder.Decision.Fault);
        Assert.Empty(primitives.Leaked(scope.Roots.Roots.Select(root => root.Handle).ToArray()));
    }

    /// <summary>
    ///     Validates that, at Block, a link into a denied folder is refused as a link before the entry behind it is
    ///     opened, so the denied content is never read and the refusal names the link, not the denied path.
    /// </summary>
    [Fact]
    public void PathWalker_TryOpen_BlockLinkIntoDenied_LinkRefusedFirst()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("secrets/a.txt");
        tree.FolderLink("innocent", tree.R("secrets"));
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Block, primitives, denyPatterns: ["secrets/**"]);

        // Act
        var file = scope.Walker.TryOpen("innocent/a.txt", OpenIntent.ReadFile);

        // Assert
        Assert.Equal(PathFault.LinkRefused, file.Decision.Fault);
        Assert.Equal("innocent", file.Decision.LinkPath);
        Assert.DoesNotContain(primitives.OpenedRealPaths, path => path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Expects the same outcome for a path in a mode over every primitives row.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="mode">The link mode.</param>
    /// <param name="path">The path as written, relative to the root.</param>
    /// <param name="expected">The expected outcome.</param>
    private static void ExpectEveryRow(TestTree tree, LinkMode mode, string path, string expected)
    {
        var failures = new List<string>();
        foreach (var (name, primitives, fast) in PrimitiveMatrix.All)
        {
            using var scope = tree.Open(mode, primitives, fast);
            var actual = scope.Outcome(path);
            if (actual != expected)
            {
                failures.Add($"{name}: {actual}");
            }
        }

        Assert.True(failures.Count == 0, $"{mode} '{path}' expected {expected} but: {string.Join("; ", failures)}");
    }

    /// <summary>
    ///     Primitives (POSIX rules) whose children are always links with unreadable targets.
    /// </summary>
    private sealed class FlappingPrimitives : IFileSystemPrimitives
    {
        /// <summary>
        ///     Gets the scripted primitives handling everything else.
        /// </summary>
        public ScriptedPrimitives Inner { get; } = new() { Rules = PathRules.Posix };

        /// <inheritdoc/>
        public PrimitiveCapabilities Capabilities => Inner.Capabilities;

        /// <inheritdoc/>
        public bool HardLinkPathsAmbiguous => false;

        /// <inheritdoc/>
        public PathRules Rules => Inner.Rules;

        /// <inheritdoc/>
        public bool OpenedNamesPinned => false;

        /// <inheritdoc/>
        public FsHandle OpenRoot(string fullyQualifiedPath) => Inner.OpenRoot(fullyQualifiedPath);

        /// <inheritdoc/>
        public FsHandle ReopenDirectory(FsHandle folder) => Inner.ReopenDirectory(folder);

        /// <inheritdoc/>
        public ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent) => new(null, ChildStatus.Link);

        /// <inheritdoc/>
        public string? ReadLink(FsHandle folder, string name) => null;

        /// <inheritdoc/>
        public KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent) => KernelResult.Defer;

        /// <inheritdoc/>
        public ChangeStatus MoveName(
            FsHandle sourceFolder,
            string sourceName,
            FsHandle destinationFolder,
            string destinationName,
            ChildMetadata expectedSource,
            ChildMetadata? replacing) =>
            Inner.MoveName(sourceFolder, sourceName, destinationFolder, destinationName, expectedSource, replacing);

        /// <inheritdoc/>
        public ChangeStatus DeleteName(FsHandle folder, string name, ChildMetadata expected) => Inner.DeleteName(folder, name, expected);

        /// <inheritdoc/>
        public EntryFacts GetInfo(FsHandle handle) => Inner.GetInfo(handle);

        /// <inheritdoc/>
        public FileSystemLocality GetLocality(FsHandle handle) => Inner.GetLocality(handle);

        /// <inheritdoc/>
        public ulong? GetMountId(FsHandle handle) => Inner.GetMountId(handle);

        /// <inheritdoc/>
        public string? GetRealPath(FsHandle handle) => Inner.GetRealPath(handle);

        /// <inheritdoc/>
        public IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder) => Inner.ListNames(folder);

        /// <inheritdoc/>
        public void SynchronizeFolder(FsHandle folder) => Inner.SynchronizeFolder(folder);

        /// <inheritdoc/>
        public CreateResult CreateFile(FsHandle folder, string name, CreatePermissions permissions) => Inner.CreateFile(folder, name, permissions);

        /// <inheritdoc/>
        public ChangeStatus CreateFolder(FsHandle folder, string name) => Inner.CreateFolder(folder, name);

        /// <inheritdoc/>
        public void ReplaceName(FsHandle folder, FsHandle source, string sourceName, string destinationName) =>
            Inner.ReplaceName(folder, source, sourceName, destinationName);

        /// <inheritdoc/>
        public void FlushFile(FsHandle file) => Inner.FlushFile(file);

        /// <inheritdoc/>
        public void FlushFolder(FsHandle folder) => Inner.FlushFolder(folder);

        /// <inheritdoc/>
        public ChangeStatus DeleteChild(FsHandle folder, string name) => Inner.DeleteChild(folder, name);

        /// <inheritdoc/>
        public ChangeStatus DeleteTreeEntry(FsHandle folder, string name) => Inner.DeleteTreeEntry(folder, name);

        /// <inheritdoc/>
        public ChangeStatus DeleteEmptyFolder(FsHandle folder, string name) => Inner.DeleteEmptyFolder(folder, name);

        /// <inheritdoc/>
        public ChangeStatus DeleteOpened(FsHandle folder, string name, FsHandle entry, EntryFacts expected) =>
            Inner.DeleteOpened(folder, name, entry, expected);

        /// <inheritdoc/>
        public UnixFileMode? GetPermissions(FsHandle handle) => Inner.GetPermissions(handle);

        /// <inheritdoc/>
        public void SetPermissions(FsHandle handle, UnixFileMode mode) => Inner.SetPermissions(handle, mode);

        /// <inheritdoc/>
        public ChildMetadata? StatChild(FsHandle folder, string name) => Inner.StatChild(folder, name);
    }

    /// <summary>
    ///     Primitives (POSIX rules) whose facts report a different link count on every read, and which remember the
    ///     last handle whose facts were read.
    /// </summary>
    private sealed class ShiftingFactsPrimitives : IFileSystemPrimitives
    {
        /// <summary>The number of fact reads so far, used as the reported link count.</summary>
        private int _reads;

        /// <summary>
        ///     Gets the scripted primitives handling everything else.
        /// </summary>
        public ScriptedPrimitives Inner { get; } = new() { Rules = PathRules.Posix };

        /// <summary>
        ///     Gets the last handle whose facts were read.
        /// </summary>
        public FsHandle? LastDecided { get; private set; }

        /// <inheritdoc/>
        public PrimitiveCapabilities Capabilities => Inner.Capabilities;

        /// <inheritdoc/>
        public bool HardLinkPathsAmbiguous => false;

        /// <inheritdoc/>
        public PathRules Rules => Inner.Rules;

        /// <inheritdoc/>
        public bool OpenedNamesPinned => false;

        /// <inheritdoc/>
        public FsHandle OpenRoot(string fullyQualifiedPath) => Inner.OpenRoot(fullyQualifiedPath);

        /// <inheritdoc/>
        public FsHandle ReopenDirectory(FsHandle folder) => Inner.ReopenDirectory(folder);

        /// <inheritdoc/>
        public ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent) => Inner.OpenChild(folder, name, intent);

        /// <inheritdoc/>
        public string? ReadLink(FsHandle folder, string name) => null;

        /// <inheritdoc/>
        public KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent) => KernelResult.Defer;

        /// <inheritdoc/>
        public ChangeStatus MoveName(
            FsHandle sourceFolder,
            string sourceName,
            FsHandle destinationFolder,
            string destinationName,
            ChildMetadata expectedSource,
            ChildMetadata? replacing) =>
            Inner.MoveName(sourceFolder, sourceName, destinationFolder, destinationName, expectedSource, replacing);

        /// <inheritdoc/>
        public ChangeStatus DeleteName(FsHandle folder, string name, ChildMetadata expected) => Inner.DeleteName(folder, name, expected);

        /// <inheritdoc/>
        public EntryFacts GetInfo(FsHandle handle)
        {
            LastDecided = handle;
            return Inner.GetInfo(handle) with { LinkCount = ++_reads };
        }

        /// <inheritdoc/>
        public FileSystemLocality GetLocality(FsHandle handle) => Inner.GetLocality(handle);

        /// <inheritdoc/>
        public ulong? GetMountId(FsHandle handle) => Inner.GetMountId(handle);

        /// <inheritdoc/>
        public string? GetRealPath(FsHandle handle) => Inner.GetRealPath(handle);

        /// <inheritdoc/>
        public IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder) => Inner.ListNames(folder);

        /// <inheritdoc/>
        public void SynchronizeFolder(FsHandle folder) => Inner.SynchronizeFolder(folder);

        /// <inheritdoc/>
        public CreateResult CreateFile(FsHandle folder, string name, CreatePermissions permissions) => Inner.CreateFile(folder, name, permissions);

        /// <inheritdoc/>
        public ChangeStatus CreateFolder(FsHandle folder, string name) => Inner.CreateFolder(folder, name);

        /// <inheritdoc/>
        public void ReplaceName(FsHandle folder, FsHandle source, string sourceName, string destinationName) =>
            Inner.ReplaceName(folder, source, sourceName, destinationName);

        /// <inheritdoc/>
        public void FlushFile(FsHandle file) => Inner.FlushFile(file);

        /// <inheritdoc/>
        public void FlushFolder(FsHandle folder) => Inner.FlushFolder(folder);

        /// <inheritdoc/>
        public ChangeStatus DeleteChild(FsHandle folder, string name) => Inner.DeleteChild(folder, name);

        /// <inheritdoc/>
        public ChangeStatus DeleteTreeEntry(FsHandle folder, string name) => Inner.DeleteTreeEntry(folder, name);

        /// <inheritdoc/>
        public ChangeStatus DeleteEmptyFolder(FsHandle folder, string name) => Inner.DeleteEmptyFolder(folder, name);

        /// <inheritdoc/>
        public ChangeStatus DeleteOpened(FsHandle folder, string name, FsHandle entry, EntryFacts expected) =>
            Inner.DeleteOpened(folder, name, entry, expected);

        /// <inheritdoc/>
        public UnixFileMode? GetPermissions(FsHandle handle) => Inner.GetPermissions(handle);

        /// <inheritdoc/>
        public void SetPermissions(FsHandle handle, UnixFileMode mode) => Inner.SetPermissions(handle, mode);

        /// <inheritdoc/>
        public ChildMetadata? StatChild(FsHandle folder, string name) => Inner.StatChild(folder, name);
    }
}
