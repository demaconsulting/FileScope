namespace DemaConsulting.FileScope.Tests.Traversal;

/// <summary>
///     Real-race tests of the TreeWalker unit: an attacker thread keeps swapping a folder with a link to the outside while
///     the walk runs, over the platform primitives with and without the kernel fast path, in every link mode.
/// </summary>
/// <remarks>
///     Race outcomes are counts, not proofs: the tests assert safety only (no outside name matched, listed, or reported,
///     and the outside unchanged) and report the outcome counts in the test output.
/// </remarks>
public class TreeWalkerRaceTests
{
    /// <summary>The test output for race reports.</summary>
    private readonly ITestOutputHelper _output;

    /// <summary>
    ///     Initializes a new instance of the <see cref="TreeWalkerRaceTests"/> class.
    /// </summary>
    /// <param name="output">The test output.</param>
    public TreeWalkerRaceTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    ///     Validates that while root/swap keeps trading places with a link to the outside, no walk ever enters the link or
    ///     lists the outside folder, without link following, in any mode (real race).
    /// </summary>
    [Fact]
    public void TreeWalkerRace_FolderSwappedForLink_LinkNeverEnteredInAnyMode()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Follow, LinkMode.Within, LinkMode.Block })
            {
                // Arrange
                using var tree = new TestTree();
                var before = tree.OutsideSnapshot();
                var primitives = new FaultInjectingPrimitives(platform);
                var counts = new OutcomeCounts();
                using (var attacker = RaceHarness.FolderSwapper(tree))
                using (var scope = tree.Open(mode, primitives, fast))
                {
                    // Act
                    attacker.Start();
                    for (var i = 0; i < RaceHarness.Iterations; i++)
                    {
                        counts.Add(Attempt(() =>
                        {
                            var report = scope.WalkTree(PatternList.Of("**/*"));
                            return report.NamesOutside() ? "outside" : $"matches={report.Matches.Count}";
                        }));
                    }

                    attacker.Stop();
                    _output.WriteLine($"{name}/{mode}: {counts} {attacker}");
                }

                // Assert
                Assert.Equal(0, counts.Get("outside"));
                Assert.DoesNotContain(primitives.ListedRealPaths, path => path == tree.Outside);
                Assert.Equal(before, tree.OutsideSnapshot());
            }
        }
    }

    /// <summary>
    ///     Runs one raced walk, reporting an operating-system error as an outcome instead of a failure.
    /// </summary>
    /// <param name="operation">The walk.</param>
    /// <returns>Its outcome, or "error:{type}".</returns>
    private static string Attempt(Func<string> operation)
    {
        try
        {
            return operation();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "error:" + ex.GetType().Name;
        }
    }
}
