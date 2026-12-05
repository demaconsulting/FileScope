namespace DemaConsulting.FileScope.Tests.Policy;

/// <summary>
///     Subsystem tests of the Policy subsystem: link modes, roots, containment, and the race-safe decision working
///     together over the platform primitives.
/// </summary>
public class PolicySubsystemTests
{
    /// <summary>
    ///     Validates that the selected link mode applies to reads, folder reach, and in-place rewrites: follow reads
    ///     through a link to the outside, within and block refuse it.
    /// </summary>
    [Fact]
    public void PolicySubsystem_LinkModes_LinkToOutside_AppliedToEveryIntent()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("escape", tree.Outside);
        using var follow = tree.Open(LinkMode.Follow);
        using var within = tree.Open(LinkMode.Within);
        using var block = tree.Open(LinkMode.Block);

        // Act / Assert: every intent gets the same mode decision
        foreach (var intent in new[] { OpenIntent.ReadFile, OpenIntent.WriteFile })
        {
            using (var opened = follow.Walker.Open("escape/f.txt", intent))
            {
                Assert.False(opened.IsDisposed);
            }

            Assert.Equal(PathFault.OutsideRoots, within.Walker.TryOpen("escape/f.txt", intent).Decision.Fault);
            Assert.Equal(PathFault.LinkRefused, block.Walker.TryOpen("escape/f.txt", intent).Decision.Fault);
        }

        Assert.Equal(PathFault.OutsideRoots, within.Walker.TryOpen("escape", OpenIntent.ReadFolder).Decision.Fault);
        Assert.Equal(PathFault.LinkRefused, block.Walker.TryOpen("escape", OpenIntent.ReadFolder).Decision.Fault);
    }

    /// <summary>
    ///     Validates that folder links (junctions on Windows, symbolic links elsewhere) are links, and that other
    ///     reparse points (for example cloud placeholders) are ordinary entries.
    /// </summary>
    [Fact]
    public void PolicySubsystem_LinkClassification_LinksRefusedOtherReparsePointsOrdinary()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.FolderLink("alias", tree.R("real"));
        using var block = tree.Open(LinkMode.Block);

        // Act / Assert: the link is a link; the folder it names is ordinary
        Assert.Equal("refused:LinkRefused", block.Outcome("alias/f.txt"));
        Assert.Equal("read:INSIDE", block.Outcome("real/f.txt"));

        // Assert: Windows classifies only name-surrogate reparse tags (symbolic link, junction) as links
        const uint reparsePoint = 0x400;
        Assert.Equal(EntryKind.Link, WindowsPrimitives.KindOf(reparsePoint, 0xA000000C));
        Assert.Equal(EntryKind.Link, WindowsPrimitives.KindOf(reparsePoint, 0xA0000003));
        Assert.Equal(EntryKind.File, WindowsPrimitives.KindOf(reparsePoint, 0x9000601A));
    }

    /// <summary>
    ///     Validates that roots are resolved to their real paths when the scope is created and that a missing root is
    ///     refused.
    /// </summary>
    [Fact]
    public void PolicySubsystem_Roots_RootThroughLinkAndMissingRoot()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("alias", tree.Outside);
        var primitives = FileSystemPrimitives.ForCurrentPlatform();

        // Act
        using var roots = RootSet.Open(primitives, tree.Root, ["alias"], LinkMode.Within, false);

        // Assert
        Assert.Equal(tree.Outside, roots.Roots[0].RealPath);
        Assert.Equal(PathFault.NotFound, Assert.Throws<PathException>(() => RootSet.Open(primitives, tree.Root, ["missing"], LinkMode.Block, false)).Fault);
    }

    /// <summary>
    ///     Validates that both the written form and the opened entry's real path must be under a root.
    /// </summary>
    [Fact]
    public void PolicySubsystem_ContainmentCheck_WrittenAndRealPathsChecked()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("escape", tree.Outside);
        using var within = tree.Open(LinkMode.Within);

        // Act / Assert: the written form escapes; the written form is inside but the entry is not
        Assert.Equal("refused:OutsideRoots", within.Outcome("../outside/f.txt"));
        Assert.Equal("refused:OutsideRoots", within.Outcome(tree.O("f.txt")));
        Assert.Equal("refused:OutsideRoots", within.Outcome("escape/f.txt"));
    }

    /// <summary>
    ///     Validates that the contained modes accept only file systems positively identified as local: a network root is
    ///     refused unless reduced guarantees are accepted, a network path needs a root accepted that way, and an entry
    ///     on a network or unknown file system under a local root is refused.
    /// </summary>
    [Fact]
    public void PolicySubsystem_LocalFileSystems_NonLocalRootsAndEntriesRefusedUnlessAccepted()
    {
        // Arrange: scripted Windows primitives with a local root holding a mounted share
        var primitives = new ScriptedPrimitives { Rules = PathRules.Windows };
        primitives.Existing.UnionWith([@"C:\root", @"\\server\share", @"\\server\share\"]);
        using var local = RootSet.Open(primitives, @"C:\root", [@"C:\root"], LinkMode.Within, false);
        using var both = RootSet.Open(primitives, @"C:\root", [@"C:\root", @"\\server\share"], LinkMode.Within, acceptReducedGuarantees: true);
        var localEvaluator = new AccessEvaluator(local);
        var bothEvaluator = new AccessEvaluator(both);
        var shareFile = new EntryFacts(EntryKind.File, 1, new FileIdentity(1, 2), FileSystemLocality.Network);
        var fuseFile = shareFile with { Locality = FileSystemLocality.Unknown };

        // Act
        var refusedRoot = Assert.Throws<PathAccessException>(() => RootSet.Open(primitives, @"C:\root", [@"C:\root", @"\\server\share"], LinkMode.Within, false));
        var written = PathSyntax.Parse(@"\\server\share\f.txt", PathRules.Windows);
        var resolved = FsPath.Resolve(@"C:\root", @"\\server\share\f.txt", PathRules.Windows);

        // Assert
        Assert.Equal(PathFault.NetworkRefused, refusedRoot.Fault);
        Assert.False(both.HasRaceSafety);
        Assert.Equal(PathFault.NetworkRefused, localEvaluator.CheckWritten(written, resolved, "x").Fault);
        Assert.True(bothEvaluator.CheckWritten(written, resolved, "x").IsAllowed);
        Assert.Equal(PathFault.NetworkRefused, localEvaluator.CheckOpened(shareFile, @"C:\root\mnt\f.txt", local.Roots[0], ["mnt", "f.txt"], OpenIntent.ReadFile, "x").Fault);
        Assert.Equal(PathFault.NetworkRefused, localEvaluator.CheckOpened(fuseFile, @"C:\root\mnt\f.txt", local.Roots[0], ["mnt", "f.txt"], OpenIntent.ReadFile, "x").Fault);
    }

    /// <summary>
    ///     Validates that the decision is made on the opened handle: a final name swapped for a link after the lexical
    ///     check is refused, and the refused handle is released.
    /// </summary>
    [Fact]
    public void PolicySubsystem_DecideOnHandle_SwapAfterCheck_RefusedAndReleased()
    {
        // Arrange: replace f.txt with a link to the outside at the moment it is opened
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var fired = false;
        primitives.Before = (operation, argument) =>
        {
            if (!fired && argument == "f.txt" && operation is PrimitiveOperation.OpenChild or PrimitiveOperation.KernelResolve)
            {
                fired = true;
                File.Delete(tree.R("f.txt"));
                tree.FolderLink("f.txt", tree.Outside);
            }
        };
        using var scope = tree.Open(LinkMode.Within, primitives);

        // Act
        var outcome = scope.Outcome("f.txt");

        // Assert
        Assert.True(fired);
        Assert.Equal("refused:OutsideRoots", outcome);
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that within mode walks link targets from held handles: an absolute target is mapped onto a root,
    ///     a target naming no root is refused, and a link loop is refused.
    /// </summary>
    [Fact]
    public void PolicySubsystem_LinkResolution_MappedRefusedAndLoop()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.FolderLink("alias", tree.R("real"));
        tree.FolderLink("escape", tree.Outside);
        tree.FolderLink("loop1", tree.R("loop2"));
        tree.FolderLink("loop2", tree.R("loop1"));
        using var within = tree.Open(LinkMode.Within, useKernelFastPath: false);

        // Act / Assert
        Assert.Equal("read:INSIDE", within.Outcome("alias/f.txt"));
        Assert.Equal("refused:OutsideRoots", within.Outcome("escape/f.txt"));
        Assert.Equal("refused:LinkRefused", within.Outcome("loop1/f.txt"));
    }

    /// <summary>
    ///     Validates that a file with two hard links is refused for reading and for rewriting in place.
    /// </summary>
    [Fact]
    public void PolicySubsystem_HardLinks_ReadAndRewriteRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hard.txt", tree.O("secret.txt"));
        using var block = tree.Open(LinkMode.Block);

        // Act / Assert
        Assert.Equal(PathFault.HardLinkRefused, block.Walker.TryOpen("hard.txt", OpenIntent.ReadFile).Decision.Fault);
        Assert.Equal(PathFault.HardLinkRefused, block.Walker.TryOpen("hard.txt", OpenIntent.WriteFile).Decision.Fault);
    }

    /// <summary>
    ///     Validates that alternate data stream names and short name aliases are refused in the contained modes (under
    ///     the Windows rules, on every platform).
    /// </summary>
    [Fact]
    public void PolicySubsystem_NameHazards_StreamAndShortNameRefused()
    {
        // Arrange
        var primitives = new ScriptedPrimitives { Rules = PathRules.Windows };
        primitives.Existing.Add(@"C:\root");
        using var roots = RootSet.Open(primitives, @"C:\root", [@"C:\root"], LinkMode.Block, false);
        var evaluator = new AccessEvaluator(roots);

        // Act / Assert
        Assert.Equal(PathFault.AlternateStream, Check(evaluator, "f.txt:hidden").Fault);
        Assert.Equal(PathFault.ShortName, Check(evaluator, @"LONGNA~1\f.txt").Fault);
        Assert.True(Check(evaluator, @"LongName\f.txt").IsAllowed);
    }

    /// <summary>
    ///     Validates that a folder opened as a file is refused with NotRegularFile.
    /// </summary>
    [Fact]
    public void PolicySubsystem_RegularFiles_FolderAsFileRefused()
    {
        // Arrange
        using var tree = new TestTree();
        Directory.CreateDirectory(tree.R("sub"));
        using var block = tree.Open(LinkMode.Block);

        // Act / Assert
        Assert.Equal(PathFault.NotRegularFile, block.Walker.TryOpen("sub", OpenIntent.ReadFile).Decision.Fault);
        Assert.Equal(PathFault.NotRegularFile, block.Walker.TryOpen("sub", OpenIntent.WriteFile).Decision.Fault);
    }

    /// <summary>
    ///     Validates that a contained scope is refused without race-safe operations unless reduced guarantees are
    ///     explicitly accepted.
    /// </summary>
    [Fact]
    public void PolicySubsystem_FailClosed_NoRaceSafetyRefusedUnlessAccepted()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = new ScriptedPrimitives { Capabilities = PrimitiveCapabilities.None };

        // Act / Assert
        Assert.Equal(PathFault.Unsupported, Assert.Throws<PathException>(() => RootSet.Open(primitives, tree.Base, ["root"], LinkMode.Within, false)).Fault);
        using var accepted = RootSet.Open(primitives, tree.Base, ["root"], LinkMode.Within, acceptReducedGuarantees: true);
        Assert.False(accepted.HasRaceSafety);
    }

    /// <summary>
    ///     Validates that a refusal reports the fault, the path as written, a one-line message naming the reason, and
    ///     a fix hint.
    /// </summary>
    [Fact]
    public void PolicySubsystem_Denials_ReportFaultInputMessageAndHint()
    {
        // Arrange
        using var tree = new TestTree();
        using var within = tree.Open(LinkMode.Within);

        // Act
        var error = Assert.Throws<PathAccessException>(() => within.Walker.Open("../outside/f.txt", OpenIntent.ReadFile));

        // Assert
        Assert.Equal(PathFault.OutsideRoots, error.Fault);
        Assert.Equal("../outside/f.txt", error.Input);
        Assert.Contains("'../outside/f.txt'", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', error.Message);
        Assert.False(string.IsNullOrEmpty(error.Hint));
        Assert.Contains(error.Hint, error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Checks a written path as the walker does.
    /// </summary>
    /// <param name="evaluator">The evaluator.</param>
    /// <param name="path">The written path.</param>
    /// <returns>The decision.</returns>
    private static PathDecision Check(AccessEvaluator evaluator, string path) =>
        evaluator.CheckWritten(
            PathSyntax.Parse(path, evaluator.Roots.Rules),
            FsPath.Resolve(evaluator.Roots.BaseDirectory, path, evaluator.Roots.Rules),
            path);
}
