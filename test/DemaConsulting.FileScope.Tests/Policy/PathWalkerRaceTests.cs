namespace DemaConsulting.FileScope.Tests.Policy;

/// <summary>
///     Race tests of the PathWalker unit: deterministic race injection at exact points of a walk, and real races
///     against an attacker thread, proving that a swap between check and use never reads outside the roots.
/// </summary>
/// <remarks>
///     Deterministic tests use <see cref="FaultInjectingPrimitives"/> hooks to swap an entry on the calling thread at
///     the exact moment under test. Real-race tests assert safety only (no outside content read, outside folder
///     unchanged) and report counts, liveness, and the naive control in the test output instead of asserting them.
/// </remarks>
public class PathWalkerRaceTests
{
    /// <summary>The test output for race reports.</summary>
    private readonly ITestOutputHelper _output;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PathWalkerRaceTests"/> class.
    /// </summary>
    /// <param name="output">The test output.</param>
    public PathWalkerRaceTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    ///     Validates that a parent folder replaced by a link to the outside after the lexical check and before it is
    ///     opened is refused (deterministic race injection).
    /// </summary>
    [Fact]
    public void PathWalkerRace_ParentSwappedBeforeOpen_Refused()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var (mode, expected) in new[] { (LinkMode.Within, "refused:OutsideRoots"), (LinkMode.Block, "refused:LinkRefused") })
            {
                // Arrange: swap/f.txt is swapped for a link to the outside just before the walk reaches it
                using var tree = new TestTree();
                tree.Write("swap/f.txt");
                var primitives = new FaultInjectingPrimitives(platform);
                var fired = false;
                primitives.Before = (operation, argument) =>
                {
                    if (!fired && IsFirstStepOf(operation, argument, "swap"))
                    {
                        fired = true;
                        Directory.Move(tree.R("swap"), tree.R("swap.hold"));
                        tree.FolderLink("swap", tree.Outside);
                    }
                };
                using var scope = tree.Open(mode, primitives, fast);

                // Act
                var outcome = scope.Outcome("swap/f.txt");

                // Assert
                Assert.True(fired, $"{name}/{mode}: injection point not reached");
                Assert.True(outcome == expected, $"{name}/{mode}: {outcome}");
                Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that a parent folder swapped for a link after the walker opened it does not redirect the walk:
    ///     the held handle still names the original folder, which within mode reads and block mode refuses as an alias
    ///     because its real path changed (deterministic race injection on the component walk).
    /// </summary>
    [Fact]
    public void PathWalkerRace_ParentSwappedAfterOpen_ReadsOriginalFolder()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: after 'swap' is held, try to swap it for a link to the outside (Windows pins held folders)
            using var tree = new TestTree();
            tree.Write("swap/f.txt");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            var swapped = false;
            var pinned = false;
            primitives.Before = (operation, argument) =>
            {
                if (operation == PrimitiveOperation.OpenChild && argument == "f.txt" && !swapped && !pinned)
                {
                    try
                    {
                        Directory.Move(tree.R("swap"), tree.R("swap.hold"));
                        tree.FolderLink("swap", tree.Outside);
                        swapped = true;
                    }
                    catch (IOException)
                    {
                        pinned = true;
                    }
                }
            };
            using var scope = tree.Open(mode, primitives, useKernelFastPath: false);

            // Act
            var outcome = scope.Outcome("swap/f.txt");

            // Assert: the original folder's file is read whether the swap happened or the handle pinned the folder; in
            // block mode a moved folder makes the real path spell other names, which is refused as an alias
            _output.WriteLine($"{mode}: swapped={swapped} pinned={pinned} outcome={outcome}");
            Assert.True(swapped || pinned, $"{mode}: injection point not reached");
            var expected = mode == LinkMode.Block && swapped ? "refused:ShortName" : "read:INSIDE";
            Assert.Equal(expected, outcome);
        }
    }

    /// <summary>
    ///     Validates that a final file replaced by a link to the outside folder just before it is opened is refused
    ///     (deterministic race injection; a junction on Windows, so no privilege is needed).
    /// </summary>
    [Fact]
    public void PathWalkerRace_FinalNameSwappedToLink_Refused()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var (mode, expected) in new[] { (LinkMode.Within, "refused:OutsideRoots"), (LinkMode.Block, "refused:LinkRefused") })
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("dir/f.txt");
                var primitives = new FaultInjectingPrimitives(platform);
                var fired = false;
                primitives.Before = (operation, argument) =>
                {
                    if (!fired && IsFinalStepOf(operation, argument))
                    {
                        fired = true;
                        File.Delete(tree.R("dir/f.txt"));
                        tree.FolderLink("dir/f.txt", tree.Outside);
                    }
                };
                using var scope = tree.Open(mode, primitives, fast);

                // Act
                var outcome = scope.Outcome("dir/f.txt");

                // Assert
                Assert.True(fired, $"{name}/{mode}: injection point not reached");
                Assert.True(outcome == expected, $"{name}/{mode}: {outcome}");
                Assert.Equal("f.txt=SECRET;secret.txt=SECRET", tree.OutsideSnapshot());
            }
        }
    }

    /// <summary>
    ///     Validates that a final file replaced by a hard link to an outside file just before it is opened is refused
    ///     (deterministic race injection; hard links need no privilege on any platform).
    /// </summary>
    [Fact]
    public void PathWalkerRace_FinalNameSwappedToHardLink_Refused()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("dir/f.txt");
                var primitives = new FaultInjectingPrimitives(platform);
                var fired = false;
                primitives.Before = (operation, argument) =>
                {
                    if (!fired && IsFinalStepOf(operation, argument))
                    {
                        fired = true;
                        File.Delete(tree.R("dir/f.txt"));
                        tree.HardLink("dir/f.txt", tree.O("secret.txt"));
                    }
                };
                using var scope = tree.Open(mode, primitives, fast);

                // Act
                var outcome = scope.Outcome("dir/f.txt");

                // Assert
                Assert.True(fired, $"{name}/{mode}: injection point not reached");
                Assert.True(outcome == "refused:HardLinkRefused", $"{name}/{mode}: {outcome}");
                Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that a hard link to an outside file whose inside name is removed after the walk opened it, and
    ///     before its facts are read, is refused and never read (deterministic race injection).
    /// </summary>
    /// <remarks>
    ///     This is the unlink-after-open attack: once the inside name is gone the file reports one link, and on Linux
    ///     its real path still names the removed inside name with a " (deleted)" marker. Windows opens every entry
    ///     without sharing deletion, so the removal fails there and the file is refused as hard-linked.
    /// </remarks>
    [Fact]
    public void PathWalkerRace_HardLinkNameRemovedAfterOpen_Refused()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange: root/hl.txt is a hard link to outside/secret.txt
                using var tree = new TestTree();
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                var primitives = new FaultInjectingPrimitives(platform);
                using var scope = tree.Open(mode, primitives, fast);

                // The hook is armed after the scope is created (opening the root reads facts too); it removes the
                // inside name after the walk opened the file and before its facts are read
                var fired = false;
                var removed = false;
                primitives.Before = (operation, _) =>
                {
                    if (!fired && operation == PrimitiveOperation.GetInfo)
                    {
                        fired = true;
                        try
                        {
                            File.Delete(tree.R("hl.txt"));
                            removed = !File.Exists(tree.R("hl.txt"));
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            // Pinned: the open handle does not share deletion (Windows)
                        }
                    }
                };

                // Act
                var outcome = scope.Outcome("hl.txt");

                // Assert: refused, never read; the platform mechanism is pinned where it is known
                _output.WriteLine($"{name}/{mode}: removed={removed} outcome={outcome}");
                Assert.True(fired, $"{name}/{mode}: injection point not reached");
                Assert.True(outcome.StartsWith("refused:", StringComparison.Ordinal), $"{name}/{mode}: {outcome}");
                Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
                if (OperatingSystem.IsLinux())
                {
                    Assert.True(removed, $"{name}/{mode}: the inside name was not removed");
                    Assert.True(outcome == "refused:Changed", $"{name}/{mode}: {outcome}");
                }
                else if (OperatingSystem.IsWindows())
                {
                    Assert.False(removed, $"{name}/{mode}: an open file was deleted");
                    Assert.True(outcome == "refused:HardLinkRefused", $"{name}/{mode}: {outcome}");
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a real attacker creating a hard link inside the root to an outside file and removing it again
    ///     never makes the walker read outside content, in both contained modes and with and without the kernel fast
    ///     path (real race).
    /// </summary>
    [Fact]
    public void PathWalkerRace_HardLinkUnlinkAttack_NeverReadsOutside()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                using var tree = new TestTree();
                using var attacker = RaceHarness.HardLinkFlipper(tree);
                RunRace($"{name}/{mode}", tree, attacker, "hl.txt", mode, platform, fast);
            }
        }
    }

    /// <summary>
    ///     Validates that a real attacker swapping a folder with a link to the outside never makes the walker read
    ///     outside content, in both contained modes and with and without the kernel fast path (real race).
    /// </summary>
    [Fact]
    public void PathWalkerRace_FolderSwapAttack_NeverReadsOutside()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                using var tree = new TestTree();
                using var attacker = RaceHarness.FolderSwapper(tree);
                RunRace($"{name}/{mode}", tree, attacker, "swap/f.txt", mode, platform, fast);
            }
        }
    }

    /// <summary>
    ///     Validates that a real attacker toggling a folder into a junction to the outside and back never makes the
    ///     walker read outside content (real race; Windows).
    /// </summary>
    [Fact]
    public void PathWalkerRace_JunctionToggleAttack_NeverReadsOutside()
    {
        RequireWindows();
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                using var tree = new TestTree();
                using var attacker = RaceHarness.JunctionToggler(tree);
                RunRace($"{name}/{mode}", tree, attacker, "swap/f.txt", mode, platform, fast);
            }
        }
    }

    /// <summary>
    ///     Validates that a real attacker re-pointing a junction between an inside folder and the outside never makes
    ///     the walker read outside content (real race; Windows).
    /// </summary>
    [Fact]
    public void PathWalkerRace_JunctionTargetFlipAttack_NeverReadsOutside()
    {
        RequireWindows();
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            using var tree = new TestTree();
            using var attacker = RaceHarness.JunctionTargetFlipper(tree);
            RunRace($"{name}/{LinkMode.Within}", tree, attacker, "swap/f.txt", LinkMode.Within, platform, fast);
        }
    }

    /// <summary>
    ///     Decides whether an operation is the step that opens dir/f.txt: the kernel fast path over the whole path, or
    ///     the component walk opening the final name.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <param name="argument">The operation's name or path argument.</param>
    /// <returns>True at the final step.</returns>
    private static bool IsFinalStepOf(PrimitiveOperation operation, string? argument) =>
        (operation == PrimitiveOperation.KernelResolve && argument == "dir/f.txt") ||
        (operation == PrimitiveOperation.OpenChild && argument == "f.txt");

    /// <summary>
    ///     Skips a Windows-only attack on other platforms.
    /// </summary>
    private static void RequireWindows() =>
        Assert.SkipUnless(OperatingSystem.IsWindows(), "junctions are a Windows attack mechanism");

    /// <summary>
    ///     Decides whether an operation is the first step that touches a top-level name: the kernel fast path over a
    ///     path starting with it, or opening it as a child.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <param name="argument">The operation's name or path argument.</param>
    /// <param name="name">The top-level name.</param>
    /// <returns>True at the first step.</returns>
    private static bool IsFirstStepOf(PrimitiveOperation operation, string? argument, string name) =>
        operation switch
        {
            PrimitiveOperation.KernelResolve => argument is not null && argument.StartsWith(name + "/", StringComparison.Ordinal),
            PrimitiveOperation.OpenChild => argument == name,
            _ => false,
        };

    /// <summary>
    ///     Runs one real race: the attacker swaps while the walker and a naive reader read in a loop; asserts that the
    ///     walker never read outside content and that the outside folder is unchanged, and reports the counts.
    /// </summary>
    /// <param name="label">The row label.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="attacker">The attacker, not yet started.</param>
    /// <param name="path">The path to read.</param>
    /// <param name="mode">The link mode.</param>
    /// <param name="primitives">The primitives.</param>
    /// <param name="fast">True to use the kernel fast path.</param>
    private void RunRace(string label, TestTree tree, Swapper attacker, string path, LinkMode mode, IFileSystemPrimitives primitives, bool fast)
    {
        // Arrange
        var before = tree.OutsideSnapshot();
        var walker = new OutcomeCounts();
        var naive = new OutcomeCounts();
        using (var scope = tree.Open(mode, primitives, fast))
        {
            // Act: interleave walker reads with naive reads while the attacker runs
            attacker.Start();
            for (var i = 0; i < RaceHarness.Iterations; i++)
            {
                walker.Add(Attempt(() => scope.Outcome(path)));
                naive.Add(Attempt(() => "read:" + File.ReadAllText(tree.R(path))));
            }

            attacker.Stop();
        }

        // Assert: safety only; liveness and the naive control are reported
        _output.WriteLine($"{label}: {attacker} walker[{walker}] naive[{naive}]");
        Assert.Equal(0, walker.Get("read:" + TestTree.Secret));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Runs one read attempt, mapping operating-system errors caused by the race to an outcome.
    /// </summary>
    /// <param name="read">The read.</param>
    /// <returns>The outcome.</returns>
    private static string Attempt(Func<string> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "error:" + ex.GetType().Name;
        }
    }
}
