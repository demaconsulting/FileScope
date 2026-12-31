namespace DemaConsulting.FileScope.Tests.Traversal;

/// <summary>
///     Unit tests of the TreeWalker unit over real trees, with fault-injecting primitives to make a swap, a listing
///     failure, or a file system that is not local happen at an exact point of the walk.
/// </summary>
public class TreeWalkerTests
{
    /// <summary>The link modes.</summary>
    private static readonly LinkMode[] Modes = [LinkMode.Follow, LinkMode.Within, LinkMode.Block];

    /// <summary>
    ///     Validates that a folder swapped for a link to the outside after its parent was listed is met as a link and never
    ///     entered, in every mode and with and without the kernel fast path (deterministic race injection).
    /// </summary>
    [Fact]
    public void TreeWalker_Walk_ChildSwappedForLinkAfterListing_NotEntered()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in Modes)
            {
                // Arrange: right after the root is listed, root/sub is moved away and a link to the outside takes its name
                using var tree = new TestTree();
                tree.Write("sub/a.txt");
                var primitives = new FaultInjectingPrimitives(platform);
                using var scope = tree.Open(mode, primitives, fast);
                var swapped = false;
                primitives.After = (operation, argument) =>
                {
                    if (!swapped && operation == PrimitiveOperation.ListNames && argument == tree.Root)
                    {
                        swapped = true;
                        Directory.Move(tree.R("sub"), tree.R("moved"));
                        tree.FolderLink("sub", tree.Outside);
                    }
                };

                // Act
                var report = scope.WalkTree(PatternList.Of("**/*.txt"));

                // Assert: nothing outside is matched or listed, and the link is reported
                var label = $"{name}/{mode}";
                Assert.True(swapped, label);
                Assert.False(report.NamesOutside(), label);
                Assert.Empty(report.Matched(tree));
                Assert.Contains(report.Diagnostics, d => d.Path == "sub" && d.Kind == PathDiagnosticKind.LinkNotEntered);
                Assert.DoesNotContain(primitives.ListedRealPaths, path => path == tree.Outside);
                Assert.Empty(primitives.Leaked(scope.Roots.Roots.Select(r => r.Handle).ToArray()));
            }
        }
    }

    /// <summary>
    ///     Validates that a link met by a block-mode walk that is asked to follow links is reported as refused with a
    ///     message that names the link itself (its path as reported), never its target.
    /// </summary>
    [Fact]
    public void TreeWalker_Walk_BlockModeLink_RefusalMessageNamesLink()
    {
        // Arrange: root/docs/shared is a link to the outside folder
        using var tree = new TestTree();
        tree.Write("docs/a.txt");
        tree.FolderLink("docs/shared", tree.Outside);
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var report = scope.WalkTree(PatternList.Of("**/*.txt"), new GlobOptions { FollowLinks = true });

        // Assert
        var refused = Assert.Single(report.Diagnostics, d => d.Kind == PathDiagnosticKind.Refused);
        Assert.Equal(PathFault.LinkRefused, refused.Fault);
        Assert.Equal("docs/shared", refused.Path);
        Assert.StartsWith("Path 'docs/shared' is a symbolic link or junction that the scope refuses;", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(tree.Outside, refused.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["docs/a.txt"], report.Matched(tree));
    }

    /// <summary>
    ///     Validates that a folder the list excludes as a whole is never listed.
    /// </summary>
    [Fact]
    public void TreeWalker_Walk_ExcludedFolder_NeverListed()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("src/a.cs");
        tree.Write("obj/b.cs");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var report = scope.WalkTree(PatternList.Of("**/*.cs", "!obj/**"));

        // Assert
        Assert.Equal(["src/a.cs"], report.Matched(tree));
        Assert.Equal([tree.Root, tree.R("src")], primitives.ListedRealPaths);
    }

    /// <summary>
    ///     Validates that with a depth limit the deeper folders are neither listed nor silently dropped: each is reported.
    /// </summary>
    [Fact]
    public void TreeWalker_Walk_MaxDepth_DeeperNotListedReported()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.md");
        tree.Write("x/b.md");
        tree.Write("x/y/c.md");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Within, primitives);

        // Act
        var zero = scope.WalkTree(PatternList.Of("**/*.md"), new GlobOptions { MaxDepth = 0 });
        var one = scope.WalkTree(PatternList.Of("**/*.md"), new GlobOptions { MaxDepth = 1 });

        // Assert
        Assert.Equal(["a.md"], zero.Matched(tree));
        Assert.Equal("x", Assert.Single(zero.Diagnostics, d => d.Kind == PathDiagnosticKind.DepthLimited).Path);
        Assert.Equal(["a.md", "x/b.md"], one.Matched(tree));
        Assert.Equal("x/y", Assert.Single(one.Diagnostics, d => d.Kind == PathDiagnosticKind.DepthLimited).Path);
        Assert.DoesNotContain(primitives.ListedRealPaths, path => path == tree.R("x/y"));
    }

    /// <summary>
    ///     Validates that a listing the operating system refuses is reported with the path and reason, and the walk
    ///     continues with the other folders.
    /// </summary>
    [Fact]
    public void TreeWalker_Walk_ListFails_UnreadableAndContinues()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a/1.txt");
        tree.Write("b/2.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            Before = (operation, argument) =>
            {
                if (operation == PrimitiveOperation.ListNames && argument == tree.R("a"))
                {
                    throw new UnauthorizedAccessException("Access is denied.");
                }
            },
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var report = scope.WalkTree(PatternList.Of("**/*.txt"));

        // Assert
        Assert.Equal(["b/2.txt"], report.Matched(tree));
        var diagnostic = Assert.Single(report.Diagnostics);
        Assert.Equal(PathDiagnosticKind.Unreadable, diagnostic.Kind);
        Assert.Equal("Path 'a' could not be read: Access is denied.", diagnostic.Message);
    }

    /// <summary>
    ///     Validates that a listing whose entry was classified on another file system is refused in the contained modes
    ///     without the opt-in, marked reduced with it, and allowed in the follow mode.
    /// </summary>
    [Fact]
    public void TreeWalker_Walk_EntryOnOtherFileSystem_RefusedOrMarked()
    {
        // Arrange: every listed entry named 'mnt' is reported as classified on another file system
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        tree.Write("g.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapEntries = entries => entries.Select(e => e.Name == "mnt" ? e with { OtherFileSystem = true } : e).ToList(),
        };
        using var refusing = tree.Open(LinkMode.Within, primitives);
        using var accepting = tree.Open(LinkMode.Within, primitives, acceptReducedGuarantees: true);
        using var trusted = tree.Open(LinkMode.Follow, primitives);
        var patterns = PatternList.Of("**/*.txt");

        // Act
        var refused = refusing.WalkTree(patterns);
        var marked = accepting.WalkTree(patterns);
        var followed = trusted.WalkTree(patterns);

        // Assert
        Assert.Empty(refused.Matched(tree));
        Assert.Equal(PathFault.NetworkRefused, Assert.Single(refused.Diagnostics).Fault);
        Assert.Equal(["g.txt", "mnt/f.txt"], marked.Matched(tree));
        Assert.True(marked.Reduced);
        Assert.Equal(["g.txt", "mnt/f.txt"], followed.Matched(tree));
        Assert.False(followed.Reduced);
    }

    /// <summary>
    ///     Validates that a folder not on a known local file system is refused in the contained modes without the opt-in
    ///     and entered and marked reduced with it.
    /// </summary>
    [Fact]
    public void TreeWalker_Walk_FolderNotLocal_RefusedOrMarked()
    {
        // Arrange: root/mnt and everything below it is on an unknown file system
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        tree.Write("g.txt");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapLocality = (real, locality) =>
                real is not null && (real == mnt || real.StartsWith(mnt + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    ? FileSystemLocality.Unknown
                    : locality,
        };
        using var refusing = tree.Open(LinkMode.Block, primitives);
        using var accepting = tree.Open(LinkMode.Block, primitives, acceptReducedGuarantees: true);

        // Act
        var refused = refusing.WalkTree(PatternList.Of("**/*.txt"));
        var marked = accepting.WalkTree(PatternList.Of("**/*.txt"));

        // Assert
        Assert.Equal(["g.txt"], refused.Matched(tree));
        var diagnostic = Assert.Single(refused.Diagnostics);
        Assert.Equal(("mnt", PathFault.NetworkRefused), (diagnostic.Path, diagnostic.Fault));
        Assert.False(refused.Reduced);
        Assert.Equal(["g.txt", "mnt/f.txt"], marked.Matched(tree));
        Assert.True(marked.Reduced);
    }

    /// <summary>
    ///     Validates that a folder on another local mount than the folder it is listed in is refused with MountCrossing
    ///     in both contained modes, with and without reduced guarantees, and never listed, so nothing below it is matched
    ///     or reported; the follow mode walks it.
    /// </summary>
    [Fact]
    public void TreeWalker_Walk_FolderOnAnotherMount_RefusedNotListed()
    {
        foreach (var (mode, accept) in new[] { (LinkMode.Within, false), (LinkMode.Block, false), (LinkMode.Within, true), (LinkMode.Block, true), (LinkMode.Follow, false) })
        {
            // Arrange: root/mnt and everything below it is on another mount
            using var tree = new TestTree();
            tree.Write("mnt/f.txt");
            tree.Write("mnt/sub/h.txt");
            tree.Write("g.txt");
            var mnt = tree.R("mnt");
            var platform = FileSystemPrimitives.ForCurrentPlatform();
            Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
            var primitives = new FaultInjectingPrimitives(platform) { MapMountId = FaultInjectingPrimitives.OtherMountAt(mnt) };
            using var scope = tree.Open(mode, primitives, acceptReducedGuarantees: accept);

            // Act
            var report = scope.WalkTree(PatternList.Of("**/*.txt"));

            // Assert
            var label = $"{mode}/accept={accept}";
            if (mode == LinkMode.Follow)
            {
                Assert.Equal(["g.txt", "mnt/f.txt", "mnt/sub/h.txt"], report.Matched(tree));
                continue;
            }

            Assert.Equal(["g.txt"], report.Matched(tree));
            var diagnostic = Assert.Single(report.Diagnostics);
            Assert.Equal((PathDiagnosticKind.Refused, "mnt", PathFault.MountCrossing), (diagnostic.Kind, diagnostic.Path, diagnostic.Fault));
            Assert.DoesNotContain(primitives.ListedRealPaths, path => path.StartsWith(mnt, StringComparison.OrdinalIgnoreCase));
            Assert.False(report.Reduced, label);
        }
    }

    /// <summary>
    ///     Validates that with link following a link back to an ancestor is skipped as already visited and the walk
    ///     completes, and that without link following it is reported as not entered.
    /// </summary>
    [Fact]
    public void TreeWalker_Walk_LinkCycle_EnteredOnce()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a/f.txt");
        tree.FolderLink("a/loop", tree.R("a"));
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var following = scope.WalkTree(PatternList.Of("**/*.txt"), new GlobOptions { FollowLinks = true });
        var notFollowing = scope.WalkTree(PatternList.Of("**/*.txt"));

        // Assert
        Assert.Equal(["a/f.txt"], following.Matched(tree));
        Assert.Equal((PathDiagnosticKind.CycleSkipped, "a/loop"), (following.Diagnostics[0].Kind, following.Diagnostics[0].Path));
        Assert.Equal(["a/f.txt"], notFollowing.Matched(tree));
        Assert.Equal(PathDiagnosticKind.LinkNotEntered, Assert.Single(notFollowing.Diagnostics).Kind);
    }

    /// <summary>
    ///     Validates that in the contained modes a selected file is opened and decided on its handle, so a file with two
    ///     hard links is refused and reported, while the follow mode selects it from the listing.
    /// </summary>
    [Fact]
    public void TreeWalker_Walk_SelectedFile_DecidedOnHandleInContainedModes()
    {
        foreach (var mode in new[] { LinkMode.Follow, LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a.txt");
            tree.HardLink("hl.txt", tree.O("secret.txt"));
            using var scope = tree.Open(mode);

            // Act
            var report = scope.WalkTree(PatternList.Of("*.txt"));

            // Assert
            if (mode == LinkMode.Follow)
            {
                Assert.Equal(["a.txt", "hl.txt"], report.Matched(tree));
            }
            else
            {
                Assert.Equal(["a.txt"], report.Matched(tree));
                var diagnostic = Assert.Single(report.Diagnostics);
                Assert.Equal(("hl.txt", PathFault.HardLinkRefused), (diagnostic.Path, diagnostic.Fault));
            }
        }
    }

    /// <summary>
    ///     Validates that a walk under deny patterns does not list below a denied folder, does not match a denied file,
    ///     and reports each as a Refused diagnostic with Denied, in both contained modes; entries that are not denied are
    ///     matched.
    /// </summary>
    [Fact]
    public void TreeWalker_Walk_DeniedFolderAndFile_NotListedReportedRefused()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("secrets/a.txt");
            tree.Write("secrets/sub/b.txt");
            tree.Write("pub/c.txt");
            tree.Write("pub/key.pem");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            using var scope = tree.Open(mode, primitives, denyPatterns: ["secrets", "**/*.pem"]);

            // Act
            var report = scope.WalkTree(PatternList.Of("**/*"));

            // Assert
            var label = mode.ToString();
            Assert.Equal(["pub/c.txt"], report.Matched(tree));
            Assert.Contains(report.Diagnostics, d => d.Path == "secrets" && d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.Denied);
            Assert.Contains(report.Diagnostics, d => d.Path == "pub/key.pem" && d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.Denied);
            Assert.DoesNotContain(primitives.ListedRealPaths, path => path.Contains("secrets", StringComparison.OrdinalIgnoreCase));
            Assert.Empty(primitives.Leaked(scope.Roots.Roots.Select(root => root.Handle).ToArray()));
            Assert.NotEmpty(report.Matches);
            Assert.True(report.Diagnostics.Count >= 2, label);
        }
    }

    /// <summary>Names with a code point that has no normalized form, built in code (an attribute cannot hold an unpaired surrogate).</summary>
    public static readonly TheoryData<string> InvalidNames = ["bad\uD800", "bad\uDC00.txt", "bad\uFFFE"];

    /// <summary>
    ///     Validates that a walk passes over an entry whose name has no normalized form (an unpaired surrogate or U+FFFE,
    ///     injected into the listing) without throwing and without opening it: it is not matched, and is silently passed
    ///     over without deny patterns; with deny patterns it is reported as a Refused diagnostic with Denied (fail closed);
    ///     the entries with valid names are matched either way.
    /// </summary>
    /// <param name="name">A name with an invalid code point.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void TreeWalker_Walk_InvalidCodePointInEntryName_PassedOverOrRefusedWhenDenyPatternsSet(string name)
    {
        foreach (var patterns in new[] { Array.Empty<string>(), ["**/*.pem"] })
        {
            // Arrange: the listing of the root holds one more entry that no file system could hold
            using var tree = new TestTree();
            tree.Write("pub/c.txt");
            tree.Write("a.txt");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
            {
                MapEntries = entries => entries.Any(entry => entry.Name == "a.txt") ? [.. entries, new DirectoryEntry(name, EntryKind.File)] : entries,
            };
            using var scope = tree.Open(LinkMode.Within, primitives, denyPatterns: patterns);

            // Act
            var report = scope.WalkTree(PatternList.Of("**/*"));

            // Assert
            var label = patterns.Length == 0 ? "plain" : "deny";
            Assert.Equal(["a.txt", "pub/c.txt"], report.Matched(tree));
            if (patterns.Length == 0)
            {
                Assert.Empty(report.Diagnostics);
            }
            else
            {
                var refused = Assert.Single(report.Diagnostics);
                Assert.Equal((name, PathDiagnosticKind.Refused, PathFault.Denied), (refused.Path, refused.Kind, refused.Fault));
            }

            Assert.Empty(primitives.Leaked(scope.Roots.Roots.Select(root => root.Handle).ToArray()));
            Assert.True(report.Matches.Count == 2, label);
        }
    }
}
