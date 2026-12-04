// SPIKE (throwaway): TOCTOU-safe primitive evidence for the FileScope design. Never merged.

using DemaConsulting.FileScope.Spike;

namespace DemaConsulting.FileScope.Tests.Spike;

/// <summary>
///     Enumeration evidence: links are not followed (block), followed loop-safely inside the root (within), or
///     followed loop-safely anywhere (follow), including a link cycle back to an ancestor.
/// </summary>
public class SpikeEnumerateTests
{
    private readonly ITestOutputHelper _output;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SpikeEnumerateTests"/> class.
    /// </summary>
    /// <param name="output">The test output.</param>
    public SpikeEnumerateTests(ITestOutputHelper output) => _output = output;

    /// <summary>Gets every policy with each directory link kind.</summary>
    public static TheoryData<string, string> PolicyKinds
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var policy in new[] { "Block", "Within", "Follow" })
            {
                data.Add(policy, "symlink");
                data.Add(policy, "junction");
            }

            return data;
        }
    }

    /// <summary>A tree with an ancestor cycle, an in-root alias and an outside link enumerates finitely under every policy.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="kind">The directory link kind.</param>
    [Theory]
    [MemberData(nameof(PolicyKinds))]
    public void SpikeRoot_Enumerate_LinkCycleAndEscape_TerminatesAndConfines(string policy, string kind)
    {
        using var tree = new SpikeTree();
        tree.Write("a/f1.txt");
        tree.Write("a/b/f2.txt");
        tree.Write("c/f3.txt");
        tree.DirectoryLink("a/b/up", Path.Combine(tree.RootReal, "a"), kind);
        tree.DirectoryLink("a/alias", Path.Combine(tree.RootReal, "c"), kind);
        tree.DirectoryLink("out", tree.OutsideReal, kind);
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy));

        var entries = root.Enumerate(string.Empty);

        var listing = string.Join(", ", entries.Select(e => $"{e.RelativePath}={e.Kind}{(e.Detail.Length > 0 ? "(" + e.Detail + ")" : string.Empty)}"));
        SpikeTree.Report(_output, $"enumerate|{policy}|{kind}|{listing}");
        Assert.Contains(entries, e => e.RelativePath == "a/b/f2.txt" && e.Kind == SpikeEntryKind.File);
        Assert.Contains(entries, e => e.RelativePath == "c/f3.txt" && e.Kind == SpikeEntryKind.File);
        switch (policy)
        {
            case "Block":
                Assert.Contains(entries, e => e.RelativePath == "a/b/up" && e.Kind == SpikeEntryKind.LinkSkipped);
                Assert.Contains(entries, e => e.RelativePath == "out" && e.Kind == SpikeEntryKind.LinkSkipped);
                Assert.DoesNotContain(entries, e => e.RelativePath.StartsWith("out/", StringComparison.Ordinal));
                break;

            case "Within":
                Assert.Contains(entries, e => e.RelativePath == "a/b/up" && e.Kind == SpikeEntryKind.CycleSkipped);
                Assert.Contains(entries, e => e.RelativePath == "out" && e.Kind == SpikeEntryKind.Refused);
                Assert.DoesNotContain(entries, e => e.RelativePath.StartsWith("out/", StringComparison.Ordinal));
                break;

            default:
                Assert.Contains(entries, e => e.RelativePath == "a/b/up" && e.Kind == SpikeEntryKind.CycleSkipped);
                Assert.Contains(entries, e => e.RelativePath == "out/outside-only.txt" && e.Kind == SpikeEntryKind.File);
                break;
        }
    }

    /// <summary>A pair of links pointing at each other is reported, not looped on.</summary>
    /// <param name="policy">The policy.</param>
    [Theory]
    [InlineData("Block")]
    [InlineData("Within")]
    [InlineData("Follow")]
    public void SpikeRoot_Enumerate_MutualLinks_Reported(string policy)
    {
        using var tree = new SpikeTree();
        tree.FileLink("l1", "l2");
        tree.FileLink("l2", "l1");
        tree.Write("f.txt");
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy));

        var entries = root.Enumerate(string.Empty);

        SpikeTree.Report(_output, $"enumerate-mutual|{policy}|{string.Join(", ", entries.Select(e => $"{e.RelativePath}={e.Kind}({e.Detail})"))}");
        Assert.Equal(3, entries.Count);
        Assert.All(
            entries.Where(e => e.RelativePath != "f.txt"),
            e => Assert.Equal(policy == "Block" ? SpikeEntryKind.LinkSkipped : SpikeEntryKind.Refused, e.Kind));
    }
}
