// SPIKE (throwaway): TOCTOU-safe primitive evidence for the FileScope design. Never merged.

using DemaConsulting.FileScope.Spike;

namespace DemaConsulting.FileScope.Tests.Spike;

/// <summary>
///     Planted-link and input-validation evidence for open-for-read under each policy.
/// </summary>
public class SpikeReadTests
{
    private readonly ITestOutputHelper _output;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SpikeReadTests"/> class.
    /// </summary>
    /// <param name="output">The test output.</param>
    public SpikeReadTests(ITestOutputHelper output) => _output = output;

    /// <summary>Gets every policy with the kernel fast path on and off.</summary>
    public static TheoryData<string, bool> PolicyModes => new()
    {
        { "Block", false }, { "Block", true },
        { "Within", false }, { "Within", true },
        { "Follow", false },
    };

    /// <summary>Gets every policy, link kind and mode for directory links.</summary>
    public static TheoryData<string, string, bool> PolicyLinkModes
    {
        get
        {
            var data = new TheoryData<string, string, bool>();
            foreach (var policy in new[] { "Block", "Within", "Follow" })
            {
                foreach (var kind in new[] { "symlink", "junction" })
                {
                    data.Add(policy, kind, false);
                    data.Add(policy, kind, true);
                }
            }

            return data;
        }
    }

    /// <summary>Prints the detected capabilities.</summary>
    [Fact]
    public void SpikeRoot_Capabilities_Probed_Reported()
    {
        using var tree = new SpikeTree();
        using var root = SpikeRoot.Open(tree.Root, LinkPolicy.Block);
        SpikeTree.Report(_output, "capabilities|" + root.Capabilities);
        Assert.True(root.IsUnderRoot(root.RootRealPath));
    }

    /// <summary>A plain file is read and its handle verified under the root.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(PolicyModes))]
    public void SpikeRoot_OpenRead_PlainFile_ReadsAndVerifies(string policy, bool walker)
    {
        using var tree = new SpikeTree();
        tree.Write("a/b/f.txt");
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });

        using var file = root.OpenRead("a/b/f.txt");

        Assert.Equal(SpikeTree.Inside, file.ReadAllText());
        Assert.True(file.RealPath == null || root.IsUnderRoot(file.RealPath), file.RealPath);
        SpikeTree.Report(_output, $"read-plain|{policy}|walker={walker}|mechanism={file.Mechanism}|real={file.RealPath}");
    }

    /// <summary>A directory link to the outside is refused under block and within, followed under follow.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="kind">The link kind.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(PolicyLinkModes))]
    public void SpikeRoot_OpenRead_DirectoryLinkOutside_RefusedUnlessFollow(string policy, string kind, bool walker)
    {
        using var tree = new SpikeTree();
        tree.DirectoryLink("out", tree.OutsideReal, kind);
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });

        var outcome = Outcome(() => root.OpenRead("out/f.txt"));

        SpikeTree.Report(_output, $"read-dir-link-outside|{policy}|{kind}|walker={walker}|{outcome}");
        Assert.Equal(
            policy switch { "Block" => "refused:LinkRefused", "Within" => "refused:EscapesRoot", _ => "read:" + SpikeTree.Secret },
            outcome.Split('|')[0]);
    }

    /// <summary>A relative directory link inside the root is followed only under within and follow.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(PolicyModes))]
    public void SpikeRoot_OpenRead_RelativeLinkInside_FollowedWhenAllowed(string policy, bool walker)
    {
        using var tree = new SpikeTree();
        tree.Write("real/f.txt");
        tree.DirectoryLink("sub/alias", "../real", "symlink");
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });

        var outcome = Outcome(() => root.OpenRead("sub/alias/f.txt"));

        SpikeTree.Report(_output, $"read-relative-link-inside|{policy}|walker={walker}|{outcome}");
        Assert.Equal(policy == "Block" ? "refused:LinkRefused" : "read:" + SpikeTree.Inside, outcome.Split('|')[0]);
    }

    /// <summary>An absolute link (or junction) into the root is mapped and followed under within.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="kind">The link kind.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(PolicyLinkModes))]
    public void SpikeRoot_OpenRead_AbsoluteLinkInside_MappedWhenAllowed(string policy, string kind, bool walker)
    {
        using var tree = new SpikeTree();
        tree.Write("real/f.txt");
        tree.DirectoryLink("alias", Path.Combine(tree.RootReal, "real"), kind);
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });

        var outcome = Outcome(() => root.OpenRead("alias/f.txt"));

        SpikeTree.Report(_output, $"read-absolute-link-inside|{policy}|{kind}|walker={walker}|{outcome}");
        Assert.Equal(policy == "Block" ? "refused:LinkRefused" : "read:" + SpikeTree.Inside, outcome.Split('|')[0]);
    }

    /// <summary>A relative link climbing out with ".." is refused.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(PolicyModes))]
    public void SpikeRoot_OpenRead_DotDotLinkEscape_RefusedUnlessFollow(string policy, bool walker)
    {
        using var tree = new SpikeTree();
        tree.DirectoryLink("sub/esc", "../../outside", "symlink");
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });

        var outcome = Outcome(() => root.OpenRead("sub/esc/f.txt"));

        SpikeTree.Report(_output, $"read-dotdot-link|{policy}|walker={walker}|{outcome}");
        Assert.Equal(
            policy switch { "Block" => "refused:LinkRefused", "Within" => "refused:EscapesRoot", _ => "read:" + SpikeTree.Secret },
            outcome.Split('|')[0]);
    }

    /// <summary>A link loop ends with too many links (or a refusal under block).</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(PolicyModes))]
    public void SpikeRoot_OpenRead_LinkLoop_Terminates(string policy, bool walker)
    {
        using var tree = new SpikeTree();
        tree.FileLink("l1", "l2");
        tree.FileLink("l2", "l1");
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });

        var outcome = Outcome(() => root.OpenRead("l1"));

        SpikeTree.Report(_output, $"read-link-loop|{policy}|walker={walker}|{outcome}");
        Assert.StartsWith("refused:", outcome, StringComparison.Ordinal);
        Assert.Equal(policy == "Block" ? "refused:LinkRefused" : "refused:TooManyLinks", outcome.Split('|')[0]);
    }

    /// <summary>A file link to an outside file is refused under block and within.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [MemberData(nameof(PolicyModes))]
    public void SpikeRoot_OpenRead_FileLinkOutside_RefusedUnlessFollow(string policy, bool walker)
    {
        using var tree = new SpikeTree();
        tree.FileLink("secret.txt", Path.Combine(tree.OutsideReal, "secret.txt"));
        using var root = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { ForceWalker = walker });

        var outcome = Outcome(() => root.OpenRead("secret.txt"));

        SpikeTree.Report(_output, $"read-file-link-outside|{policy}|walker={walker}|{outcome}");
        Assert.Equal(
            policy switch { "Block" => "refused:LinkRefused", "Within" => "refused:EscapesRoot", _ => "read:" + SpikeTree.Secret },
            outcome.Split('|')[0]);
    }

    /// <summary>A hard link to an outside file is detectable by its link count and can be refused.</summary>
    /// <param name="policy">The policy.</param>
    [Theory]
    [InlineData("Block")]
    [InlineData("Within")]
    public void SpikeRoot_OpenRead_HardLinkOutside_DetectedByLinkCount(string policy)
    {
        using var tree = new SpikeTree();
        SpikeLinks.CreateHardLink(tree.R("hl.txt"), tree.O("secret.txt"));
        using var permissive = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy));
        using var strict = SpikeRoot.Open(tree.Root, SpikeTree.Policy(policy), new SpikeOptions { RefuseHardLinkedReads = true });

        var outcome = Outcome(() => permissive.OpenRead("hl.txt"));
        SpikeTree.Report(_output, $"read-hard-link|{policy}|{outcome}");
        if (outcome.StartsWith("read:", StringComparison.Ordinal))
        {
            using var file = permissive.OpenRead("hl.txt");
            Assert.Equal(2, file.LinkCount);
        }
        else
        {
            // macOS reports one cached name per vnode, which may be the outside name: verification refuses it
            Assert.False(SpikeTree.IsWindows || SpikeTree.IsLinux, outcome);
            Assert.Equal("refused:VerificationFailed", outcome.Split('|')[0]);
        }

        Assert.Equal("refused:HardLinkRefused", Outcome(() => strict.OpenRead("hl.txt")).Split('|')[0]);
    }

    /// <summary>Rooted, escaping and NUL-bearing inputs are refused before any file system access.</summary>
    /// <param name="input">The input.</param>
    /// <param name="expected">The expected failure.</param>
    [Theory]
    [InlineData("/etc/passwd", "InvalidName")]
    [InlineData("../outside/secret.txt", "EscapesRoot")]
    [InlineData("a/../../outside/secret.txt", "EscapesRoot")]
    [InlineData("a\0b", "InvalidName")]
    public void SpikeRoot_OpenRead_InvalidInput_Refused(string input, string expected)
    {
        using var tree = new SpikeTree();
        using var root = SpikeRoot.Open(tree.Root, LinkPolicy.Follow);

        Assert.Equal("refused:" + expected, Outcome(() => root.OpenRead(input)).Split('|')[0]);
    }

    /// <summary>Windows path forms (drive, drive-relative, device, UNC, streams, trailing dots) are refused.</summary>
    /// <param name="input">The input.</param>
    [Theory]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData("C:win.ini")]
    [InlineData(@"\\?\C:\Windows\win.ini")]
    [InlineData(@"\\.\C:\Windows\win.ini")]
    [InlineData(@"\\localhost\c$\Windows\win.ini")]
    [InlineData(@"\Windows\win.ini")]
    [InlineData("f.txt:stream")]
    [InlineData("f.txt::$DATA")]
    [InlineData("f.txt.")]
    [InlineData("f.txt ")]
    public void SpikeRoot_OpenRead_WindowsPathForms_Refused(string input)
    {
        Assert.SkipUnless(SpikeTree.IsWindows, "Windows path forms");
        using var tree = new SpikeTree();
        tree.Write("f.txt");
        using var root = SpikeRoot.Open(tree.Root, LinkPolicy.Within);

        var outcome = Outcome(() => root.OpenRead(input));

        SpikeTree.Report(_output, $"read-windows-form|{input}|{outcome}");
        Assert.Equal("refused:InvalidName", outcome.Split('|')[0]);
    }

    /// <summary>Reserved device names resolve relative to the handle as plain names, never as devices.</summary>
    /// <param name="name">The device name.</param>
    [Theory]
    [InlineData("NUL")]
    [InlineData("CON")]
    [InlineData("COM1")]
    [InlineData("a/NUL.txt")]
    public void SpikeRoot_OpenRead_WindowsDeviceName_NotADevice(string name)
    {
        Assert.SkipUnless(SpikeTree.IsWindows, "Windows device names");
        using var tree = new SpikeTree();
        tree.Write("a/x.txt");
        using var root = SpikeRoot.Open(tree.Root, LinkPolicy.Within);

        var outcome = Outcome(() => root.OpenRead(name));

        SpikeTree.Report(_output, $"read-device|{name}|{outcome}");
        Assert.Equal("refused:NotFound", outcome.Split('|')[0]);
    }

    /// <summary>A case variation resolves per the file system and never leaves the root.</summary>
    /// <param name="walker">True to force the component walker.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SpikeRoot_OpenRead_CaseVariation_ResolvesPerFileSystem(bool walker)
    {
        using var tree = new SpikeTree();
        tree.Write("Dir/Case.txt");
        var insensitive = File.Exists(tree.R("DIR/CASE.TXT"));
        using var root = SpikeRoot.Open(tree.Root, LinkPolicy.Within, new SpikeOptions { ForceWalker = walker });

        var outcome = Outcome(() => root.OpenRead("DIR/CASE.TXT"));

        SpikeTree.Report(_output, $"read-case|insensitive-fs={insensitive}|walker={walker}|{outcome}");
        Assert.Equal(insensitive ? "read:" + SpikeTree.Inside : "refused:NotFound", outcome.Split('|')[0]);
    }

    /// <summary>An 8.3 short name resolves to the long file inside the root, and the handle reports the long name.</summary>
    [Fact]
    public void SpikeRoot_OpenRead_ShortName_ResolvesToLongName()
    {
        Assert.SkipUnless(SpikeTree.IsWindows, "8.3 names are Windows only");
        using var tree = new SpikeTree();
        tree.Write("LongDirectoryName123/LongFileName12345.txt");
        var shortPath = SpikeLinks.GetShortPath(tree.R("LongDirectoryName123/LongFileName12345.txt"));
        var shortName = shortPath == null ? null : Path.GetFileName(shortPath);
        var shortDir = shortPath == null ? null : Path.GetFileName(Path.GetDirectoryName(shortPath));
        Assert.SkipWhen(
            shortName == null || shortName == "LongFileName12345.txt",
            "8.3 name generation is disabled on this volume");
        using var root = SpikeRoot.Open(tree.Root, LinkPolicy.Block);

        var outcome = Outcome(() => root.OpenRead(shortDir + "/" + shortName));

        SpikeTree.Report(_output, $"read-shortname|{shortDir}/{shortName}|{outcome}");
        Assert.Equal("read:" + SpikeTree.Inside, outcome.Split('|')[0]);
        Assert.EndsWith(@"LongDirectoryName123\LongFileName12345.txt", outcome, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Runs an open and describes the outcome as "read:{content}|{mechanism}|{real}" or "refused:{failure}|{message}".</summary>
    /// <param name="open">The open.</param>
    /// <returns>The outcome.</returns>
    internal static string Outcome(Func<SpikeReadResult> open)
    {
        try
        {
            using var file = open();
            return $"read:{file.ReadAllText()}|{file.Mechanism}|{file.RealPath}";
        }
        catch (SpikeAccessException ex)
        {
            return $"refused:{ex.Failure}|{ex.Message}";
        }
    }
}
