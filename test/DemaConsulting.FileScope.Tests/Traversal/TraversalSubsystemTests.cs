namespace DemaConsulting.FileScope.Tests.Traversal;

/// <summary>
///     Subsystem tests of the Traversal subsystem: GlobEnumerator, TreeWalker, and VisitedSet together over the Policy
///     walk (the path every <see cref="Scope.Glob"/> takes) and the Glob pattern lists, on real temporary trees.
/// </summary>
public class TraversalSubsystemTests
{
    /// <summary>
    ///     Validates that a link to a folder found during a walk is not entered without link following, and is reported.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_LinkRecursion_DiscoveredLink_NotEnteredAndReported()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.FolderLink("link", tree.R("real"));
        using var scope = tree.Open(LinkMode.Follow);

        // Act
        var result = scope.Glob(PatternList.Of("**/*.txt"));

        // Assert
        Assert.Equal(["real/f.txt"], result.Matched(tree));
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal((PathDiagnosticKind.LinkNotEntered, "link"), (diagnostic.Kind, diagnostic.Path));
    }

    /// <summary>
    ///     Validates that with link following the link is entered and the folder it names is entered once.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_LinkRecursion_FollowLinksOption_EnteredOnce()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("z-real/f.txt");
        tree.FolderLink("link", tree.R("z-real"));
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var result = scope.Glob(PatternList.Of("**/*.txt"), new GlobOptions { FollowLinks = true });

        // Assert: 'link' sorts first and is entered; 'z-real' is the same folder
        Assert.Equal(["link/f.txt"], result.Matched(tree));
        Assert.Equal((PathDiagnosticKind.CycleSkipped, "z-real"), (result.Diagnostics[0].Kind, result.Diagnostics[0].Path));
    }

    /// <summary>
    ///     Validates that a link named by a literal segment of a pattern's tail is entered in the follow and within modes,
    ///     and refused in the block mode.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_ExplicitRoots_LiteralLinkSegment_Entered()
    {
        // Arrange: a/data is a link to root/store, named literally after the wildcard segment
        using var tree = new TestTree();
        tree.Write("store/f.txt");
        tree.Folder("a");
        tree.FolderLink("a/data", tree.R("store"));
        var patterns = PatternList.Of("*/data/*.txt");

        foreach (var mode in new[] { LinkMode.Follow, LinkMode.Within, LinkMode.Block })
        {
            using var scope = tree.Open(mode);

            // Act
            var result = scope.Glob(patterns);

            // Assert
            if (mode == LinkMode.Block)
            {
                Assert.Empty(result.Matches);
                Assert.Contains(result.Diagnostics, d => d.Path == "a/data" && d.Fault == PathFault.LinkRefused);
            }
            else
            {
                Assert.Equal(["a/data/f.txt"], result.Matched(tree));
            }
        }
    }

    /// <summary>
    ///     Validates that a link to an ancestor is skipped as already visited, so a following walk completes.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_CycleSafe_LinkToAncestor_CycleSkippedReported()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a/b/f.txt");
        tree.FolderLink("a/b/up", tree.R("a"));
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var result = scope.Glob(PatternList.Of("**/*.txt"), new GlobOptions { FollowLinks = true });

        // Assert
        Assert.Equal(["a/b/f.txt"], result.Matched(tree));
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal((PathDiagnosticKind.CycleSkipped, "a/b/up"), (diagnostic.Kind, diagnostic.Path));
    }

    /// <summary>
    ///     Validates that two sibling links to one folder enter it once: the second is skipped as already visited.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_CycleSafe_SiblingAliases_SecondSkipped()
    {
        // Arrange: the target is outside the walked base, so only the links lead to it
        using var tree = new TestTree();
        tree.Write("target/f.txt");
        tree.Folder("walk");
        tree.FolderLink("walk/one", tree.R("target"));
        tree.FolderLink("walk/two", tree.R("target"));
        using var scope = tree.Open(LinkMode.Follow);

        // Act
        var result = scope.Glob(PatternList.Of("walk/**/*.txt"), new GlobOptions { FollowLinks = true });

        // Assert
        Assert.Equal(["walk/one/f.txt"], result.Matched(tree));
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal((PathDiagnosticKind.CycleSkipped, "walk/two"), (diagnostic.Kind, diagnostic.Path));
    }

    /// <summary>
    ///     Validates that files selected by several patterns are returned once, in ordinal order.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_Results_DuplicatesAcrossPatterns_ReturnedOnceSorted()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("b.md");
        tree.Write("a/c.md");
        tree.Write("A.md");
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var result = scope.Glob(PatternList.Of("*.md", "**/*.md", "b.md"));

        // Assert
        Assert.Equal(["A.md", "a/c.md", "b.md"], result.Matched(tree));
    }

    /// <summary>
    ///     Validates that each match carries its full path, its path relative to the deciding pattern's base, and that
    ///     pattern as written.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_Results_EachMatch_CarriesFullRelativeAndPattern()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/guide/a.md");
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var result = scope.Glob(PatternList.Of("docs/**/*.md"));

        // Assert
        var match = Assert.Single(result.Matches);
        Assert.Equal(tree.R("docs/guide/a.md"), match.FullPath);
        Assert.Equal("guide/a.md", match.RelativePath);
        Assert.Equal("docs/**/*.md", match.Pattern);
    }

    /// <summary>
    ///     Validates that a folder an exclusion removes is not listed, and that nothing outside a pattern's base is.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_Prune_ExcludedFolder_NoListingCall()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.md");
        tree.Write("docs/generated/b.md");
        tree.Write("src/c.md");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var result = scope.Glob(PatternList.Of("docs/**/*.md", "!docs/generated/**"));

        // Assert
        Assert.Equal(["docs/a.md"], result.Matched(tree));
        Assert.Equal([tree.R("docs")], primitives.ListedRealPaths);
    }

    /// <summary>
    ///     Validates the reporting: counts of every pattern, missing literal paths, and unreadable folders with their
    ///     reason.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_Reporting_CountsMissingLiteralsAndUnreadable()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("ok/a.md");
        tree.Write("locked/b.md");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            Before = (operation, argument) =>
            {
                if (operation == PrimitiveOperation.ListNames && argument == tree.R("locked"))
                {
                    throw new IOException("The device is not ready.");
                }
            },
        };
        using var scope = tree.Open(LinkMode.Within, primitives);

        // Act
        var result = scope.Glob(PatternList.Of("**/*.md", "missing.md"));

        // Assert
        Assert.Equal(1, result.MatchCounts["**/*.md"]);
        Assert.Equal(["missing.md"], result.MissingLiterals);
        Assert.Equal(
            [(PathDiagnosticKind.Unreadable, "locked"), (PathDiagnosticKind.MissingLiteral, "missing.md")],
            result.Diagnostics.Select(d => (d.Kind, d.Path)));
        Assert.Contains("The device is not ready", result.Diagnostics[0].Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates that a file whose full path is longer than 260 characters is listed and matched, never crashing the
    ///     walk.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_Reporting_PathLongerThan260_ListedNotCrashed()
    {
        // Arrange: nested folders of 50 characters each, about 400 characters in all
        using var tree = new TestTree();
        var relative = string.Join('/', Enumerable.Repeat(new string('d', 50), 8)) + "/deep.txt";
        tree.Write(relative);
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var result = scope.Glob(PatternList.Of("**/deep.txt"));

        // Assert
        var match = Assert.Single(result.Matches);
        Assert.True(match.FullPath.Length > 260);
        Assert.Equal(relative, match.RelativePath);
        Assert.Empty(result.Diagnostics);
    }

    /// <summary>
    ///     Validates that a folder swapped for a link to the outside during a contained walk is not entered.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_ContainedListing_FolderSwappedDuringWalk_NotEntered()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: after root is listed, root/sub becomes a link to the outside
            using var tree = new TestTree();
            tree.Write("sub/a.txt");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            using var scope = tree.Open(mode, primitives);
            primitives.After = (operation, argument) =>
            {
                if (operation == PrimitiveOperation.ListNames && argument == tree.Root && !Directory.Exists(tree.R("moved")))
                {
                    Directory.Move(tree.R("sub"), tree.R("moved"));
                    tree.FolderLink("sub", tree.Outside);
                }
            };

            // Act
            var result = scope.Glob(PatternList.Of("**/*"), new GlobOptions { FollowLinks = true });

            // Assert: the link is decided by the link mode and nothing outside is listed or matched
            Assert.Empty(result.Matches);
            Assert.DoesNotContain(primitives.ListedRealPaths, path => path == tree.Outside);
            Assert.Contains(result.Diagnostics, d => d.Path == "sub" && d.Kind == PathDiagnosticKind.Refused);
        }
    }

    /// <summary>
    ///     Validates that the depth limit stops below each pattern's base and reports the folders it did not enter.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_DepthLimit_DeeperFoldersReported()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.md");
        tree.Write("docs/api/b.md");
        tree.Write("docs/api/v1/c.md");
        using var scope = tree.Open(LinkMode.Within);

        // Act: the depth counts from each pattern's own base
        var outer = scope.Glob(PatternList.Of("docs/**/*.md"), new GlobOptions { MaxDepth = 0 });
        var inner = scope.Glob(PatternList.Of("docs/api/**/*.md"), new GlobOptions { MaxDepth = 0 });

        // Assert
        Assert.Equal(["docs/a.md"], outer.Matched(tree));
        Assert.Equal("docs/api", Assert.Single(outer.Diagnostics).Path);
        Assert.Equal(["docs/api/b.md"], inner.Matched(tree));
        Assert.Equal("docs/api/v1", Assert.Single(inner.Diagnostics).Path);
    }

    /// <summary>
    ///     Validates that in the contained modes a matched file with two hard links is refused, not matched, and matched
    ///     in the follow mode, which has no boundary.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_DecideMatches_HardLinkedFile_RefusedNotMatched()
    {
        foreach (var mode in new[] { LinkMode.Follow, LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.HardLink("hl.txt", tree.O("secret.txt"));
            using var scope = tree.Open(mode);

            // Act
            var result = scope.Glob(PatternList.Of("*.txt"));

            // Assert
            if (mode == LinkMode.Follow)
            {
                Assert.Equal(["hl.txt"], result.Matched(tree));
            }
            else
            {
                Assert.Empty(result.Matches);
                Assert.Equal(PathFault.HardLinkRefused, Assert.Single(result.Diagnostics, d => d.Kind == PathDiagnosticKind.Refused).Fault);
            }
        }
    }

    /// <summary>
    ///     Validates that a mount not known to be local inside a local root is refused without the opt-in and matched and
    ///     marked reduced with it.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_ReducedGuarantees_MountNotLocal_RefusedOrMarked()
    {
        // Arrange: root/mnt and everything below it is on an unknown file system
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapLocality = (real, locality) =>
                real is not null && (real == mnt || real.StartsWith(mnt + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    ? FileSystemLocality.Unknown
                    : locality,
        };
        using var refusing = tree.Open(LinkMode.Within, primitives);
        using var accepting = tree.Open(LinkMode.Within, primitives, acceptReducedGuarantees: true);

        // Act
        var refused = refusing.Glob(PatternList.Of("mnt/*.txt"));
        var marked = accepting.Glob(PatternList.Of("mnt/*.txt"));

        // Assert
        Assert.Empty(refused.Matches);
        Assert.Equal(PathFault.NetworkRefused, Assert.Single(refused.Diagnostics).Fault);
        Assert.False(refused.ReducedGuarantees);
        Assert.Equal(["mnt/f.txt"], marked.Matched(tree));
        Assert.True(marked.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that a folder on another local mount inside a root is refused with MountCrossing, whether the walk
    ///     meets it below a base or a pattern's literal base enters it, in both contained modes and with reduced
    ///     guarantees accepted, and that it is never listed.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_Glob_FolderOnAnotherMount_RefusedNotListed()
    {
        foreach (var (mode, accept) in new[] { (LinkMode.Within, false), (LinkMode.Block, false), (LinkMode.Within, true), (LinkMode.Block, true) })
        {
            // Arrange: root/mnt and everything below it is on another mount
            using var tree = new TestTree();
            tree.Write("mnt/f.txt");
            tree.Write("g.txt");
            var mnt = tree.R("mnt");
            var platform = FileSystemPrimitives.ForCurrentPlatform();
            Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
            var primitives = new FaultInjectingPrimitives(platform) { MapMountId = FaultInjectingPrimitives.OtherMountAt(mnt) };
            using var scope = tree.Open(mode, primitives, acceptReducedGuarantees: accept);

            // Act
            var below = scope.Glob(PatternList.Of("**/*.txt"));
            var based = scope.Glob(PatternList.Of("mnt/*.txt"));

            // Assert
            var label = $"{mode}/accept={accept}";
            Assert.Equal(["g.txt"], below.Matched(tree));
            Assert.Empty(based.Matches);
            Assert.Contains(below.Diagnostics, d => d.Kind == PathDiagnosticKind.Refused && d.Path == "mnt" && d.Fault == PathFault.MountCrossing);
            Assert.Contains(based.Diagnostics, d => d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.MountCrossing);
            Assert.DoesNotContain(primitives.ListedRealPaths, path => path.StartsWith(mnt, StringComparison.OrdinalIgnoreCase));
            Assert.False(below.ReducedGuarantees, label);
        }
    }

    /// <summary>
    ///     Validates the Traversal subsystem with deny patterns through the public scope: a glob matches what is not denied
    ///     and reports every denied folder and file as a Refused diagnostic, and the diagnostics are sorted
    ///     deterministically (by path, then kind) however many entries are denied.
    /// </summary>
    [Fact]
    public void TraversalSubsystem_Glob_DeniedEntriesReportedAsRefusedDiagnostics()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a/ok.txt");
            tree.Write("a/.git/config");
            tree.Write("b/.git/config");
            tree.Write("b/key.pem");
            tree.Write("b/fine.txt");
            using var scope = tree.OpenScope(mode, denyPatterns: ["**/.git", "**/*.pem"]);

            // Act
            var result = scope.Glob(PatternList.Of("**/*"));

            // Assert
            var denied = result.Diagnostics.Where(d => d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.Denied).Select(d => d.Path).ToList();
            Assert.Equal(["a/ok.txt", "b/fine.txt"], result.Matches.Select(match => match.RelativePath));
            Assert.Equal(["a/.git", "b/.git", "b/key.pem"], denied);
            Assert.Equal(denied.Order(StringComparer.Ordinal), denied);
        }
    }
}
