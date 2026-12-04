// SPIKE (throwaway): TOCTOU-safe primitive evidence for the FileScope design. Never merged.

using System.Text;
using DemaConsulting.FileScope.Spike;

namespace DemaConsulting.FileScope.Tests.Spike;

/// <summary>
///     Planted-link evidence for create-new and atomic replace under each policy.
/// </summary>
public class SpikeWriteTests
{
    private readonly ITestOutputHelper _output;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SpikeWriteTests"/> class.
    /// </summary>
    /// <param name="output">The test output.</param>
    public SpikeWriteTests(ITestOutputHelper output) => _output = output;

    /// <summary>A new file is created once; a second create-new fails.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(SpikeReadTests.PolicyModes), MemberType = typeof(SpikeReadTests))]
    public void SpikeRoot_CreateNew_PlainFile_CreatesOnce(string policy, bool walker)
    {
        using var tree = new SpikeTree();
        Directory.CreateDirectory(tree.R("a/b"));
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });

        root.CreateNew("a/b/new.txt", Bytes("one"));
        var second = Outcome(() => root.CreateNew("a/b/new.txt", Bytes("two")));

        Assert.Equal("one", File.ReadAllText(tree.R("a/b/new.txt")));
        Assert.Equal("refused:AlreadyExists", second);
    }

    /// <summary>Create-new through a directory link to the outside never creates outside under block or within.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="kind">The link kind.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(SpikeReadTests.PolicyLinkModes), MemberType = typeof(SpikeReadTests))]
    public void SpikeRoot_CreateNew_DirectoryLinkOutside_NeverWritesOutside(string policy, string kind, bool walker)
    {
        using var tree = new SpikeTree();
        tree.DirectoryLink("out", tree.OutsideReal, kind);
        var before = tree.OutsideSnapshot();
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });

        var outcome = Outcome(() => root.CreateNew("out/new.txt", Bytes("planted")));

        SpikeTree.Report(_output, $"create-dir-link-outside|{policy}|{kind}|walker={walker}|{outcome}");
        if (policy == "Follow")
        {
            Assert.Equal("ok", outcome);
            return;
        }

        Assert.Equal(policy == "Block" ? "refused:LinkRefused" : "refused:EscapesRoot", outcome);
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>Create-new on a dangling link never creates the link target (O_EXCL / FILE_CREATE semantics).</summary>
    /// <param name="policy">The policy.</param>
    [Theory]
    [InlineData("Block")]
    [InlineData("Within")]
    [InlineData("Follow")]
    public void SpikeRoot_CreateNew_DanglingLink_NeverCreatesTarget(string policy)
    {
        using var tree = new SpikeTree();
        tree.FileLink("dangling.txt", Path.Combine(tree.OutsideReal, "created.txt"));
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy));

        var outcome = Outcome(() => root.CreateNew("dangling.txt", Bytes("planted")));

        SpikeTree.Report(_output, $"create-dangling|{policy}|{outcome}");
        Assert.Equal("refused:AlreadyExists", outcome);
        Assert.False(File.Exists(tree.O("created.txt")));
    }

    /// <summary>Replace on a link to an outside file replaces the link (within/follow) or refuses (block); never writes through.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(SpikeReadTests.PolicyModes), MemberType = typeof(SpikeReadTests))]
    public void SpikeRoot_Replace_FileLinkOutside_NeverWritesThrough(string policy, bool walker)
    {
        using var tree = new SpikeTree();
        tree.FileLink("dest.txt", Path.Combine(tree.OutsideReal, "secret.txt"));
        var before = tree.OutsideSnapshot();
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });

        var outcome = Outcome(() => root.Replace("dest.txt", Bytes("replaced")));

        SpikeTree.Report(_output, $"replace-file-link-outside|{policy}|walker={walker}|{outcome}");
        Assert.Equal(before, tree.OutsideSnapshot());
        if (policy == "Block")
        {
            Assert.Equal("refused:LinkRefused", outcome);
            return;
        }

        Assert.Equal("ok", outcome);
        Assert.Equal(0, (int)(File.GetAttributes(tree.R("dest.txt")) & FileAttributes.ReparsePoint));
        Assert.Equal("replaced", File.ReadAllText(tree.R("dest.txt")));
    }

    /// <summary>Replace on a hard link to an outside file refuses (block/within) or breaks the link (follow); never writes through.</summary>
    /// <param name="policy">The policy.</param>
    [Theory]
    [InlineData("Block")]
    [InlineData("Within")]
    [InlineData("Follow")]
    public void SpikeRoot_Replace_HardLinkOutside_NeverWritesThrough(string policy)
    {
        using var tree = new SpikeTree();
        SpikeLinks.CreateHardLink(tree.R("hl.txt"), tree.O("secret.txt"));
        var before = tree.OutsideSnapshot();
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy));

        var outcome = Outcome(() => root.Replace("hl.txt", Bytes("replaced")));

        SpikeTree.Report(_output, $"replace-hard-link|{policy}|{outcome}");
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.Equal(policy == "Follow" ? "ok" : "refused:HardLinkRefused", outcome);
    }

    /// <summary>Replace writes the new content atomically and leaves no temporary file.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(SpikeReadTests.PolicyModes), MemberType = typeof(SpikeReadTests))]
    public void SpikeRoot_Replace_ExistingFile_ReplacesAtomically(string policy, bool walker)
    {
        using var tree = new SpikeTree();
        tree.Write("a/f.txt", "old");
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });

        root.Replace("a/f.txt", Bytes("new"));
        root.Replace("a/g.txt", Bytes("created"));

        Assert.Equal("new", File.ReadAllText(tree.R("a/f.txt")));
        Assert.Equal("created", File.ReadAllText(tree.R("a/g.txt")));
        Assert.Equal(["f.txt", "g.txt"], Directory.GetFiles(tree.R("a")).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
    }

    /// <summary>Runs a write and describes the outcome as "ok" or "refused:{failure}".</summary>
    /// <param name="write">The write.</param>
    /// <returns>The outcome.</returns>
    internal static string Outcome(Action write)
    {
        try
        {
            write();
            return "ok";
        }
        catch (SpikeAccessException ex)
        {
            return $"refused:{ex.Failure}";
        }
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
