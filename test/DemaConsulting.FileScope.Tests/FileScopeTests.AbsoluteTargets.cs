namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of absolute link targets at the Within and Block levels: where the target of a link lands is decided
///     by the folders its path stands in (file identity), never by the spelling of the target. A junction (Windows) or a
///     symbolic link (elsewhere) is created with the target text a test chooses, and every case reads a file, lists a
///     folder, and writes a file through the link, so the read, list, and write-through paths are all covered. Through the
///     public API only, apart from the scripted links, which use the primitives that report a link at a name.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates that an absolute target that stands in a root through an alias lands under that root: a link to the
    ///     root, a link to a folder above it, and a link to either link (a chain of aliases) are all read, listed, and
    ///     written through at Within; a target that reaches the outside folder through the same aliases stays refused;
    ///     and Block refuses every one of the links.
    /// </summary>
    [Fact]
    public void FileScope_AbsoluteTarget_ThroughAliasOfRootOrAncestor_WithinFollowsOutsideAndBlockRefused()
    {
        // Arrange: root/real/f.txt; aliases of the root, of the base folder above it, and of the first alias
        using var tree = new TestTree();
        tree.Write("real/f.txt", "REAL");
        var aliasOfRoot = Path.Join(tree.Base, "alias-of-root");
        var aliasOfBase = Path.Join(tree.Base, "alias-of-base");
        var aliasOfAlias = Path.Join(tree.Base, "alias-of-alias");
        TestTree.CreateFolderLinkToLink(aliasOfRoot, tree.Root);
        TestTree.CreateFolderLinkToLink(aliasOfBase, tree.Base);
        TestTree.CreateFolderLinkToLink(aliasOfAlias, aliasOfRoot);
        string[] inside = ["via-root", "via-base", "via-alias"];
        TestTree.CreateFolderLinkToLink(tree.R("via-root"), Path.Join(aliasOfRoot, "real"));
        TestTree.CreateFolderLinkToLink(tree.R("via-base"), Path.Join(aliasOfBase, "root", "real"));
        TestTree.CreateFolderLinkToLink(tree.R("via-alias"), Path.Join(aliasOfAlias, "real"));
        TestTree.CreateFolderLinkToLink(tree.R("via-outside"), Path.Join(aliasOfBase, "outside"));
        var before = tree.OutsideSnapshot();
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var withinInside = inside.Select(name => ProbeLinkFolder(within, tree.R(name))).ToList();
        var withinOutside = ProbeLinkFolder(within, tree.R("via-outside"));
        var blockInside = inside.Select(name => ProbeLinkFolder(block, tree.R(name))).ToList();

        // Assert
        Assert.All(withinInside, probe => Assert.Equal(new[] { "read:REAL", "listed:f.txt", "written" }, probe));
        Assert.Equal(Refused("OutsideRoots"), withinOutside);
        Assert.All(blockInside, probe => Assert.Equal(Refused("LinkRefused"), probe));
        Assert.Equal("NEW", File.ReadAllText(tree.R("real/new-via-root.txt")));
        Assert.Equal("NEW", File.ReadAllText(tree.R("real/new-via-base.txt")));
        Assert.Equal("NEW", File.ReadAllText(tree.R("real/new-via-alias.txt")));
        Assert.False(File.Exists(tree.R("real/new-via-outside.txt")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that an absolute target spelled as a case variant of the root's path lands where the file system says:
    ///     under the root where the folder ignores case (it is the same folder), and nowhere where it does not (a folder
    ///     named differently is another folder), at Within, and the link is refused at Block either way. The outcome is
    ///     the one the old text comparison gave on these file systems (a pin); the case a text comparison cannot tell
    ///     (a case-sensitive folder on a case-insensitive default) is not made on any machine this test runs on.
    /// </summary>
    [Fact]
    public void FileScope_AbsoluteTarget_CaseVariantOfRoot_LandsByFileSystem()
    {
        // Arrange: root/via links to the upper-case spelling of root/real
        using var tree = new TestTree();
        tree.Write("real/f.txt", "REAL");
        var ignoresCase = tree.IgnoresCase();
        TestTree.CreateFolderLinkToLink(tree.R("via"), Path.Join(tree.Root.ToUpperInvariant(), "real"));
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var withinProbe = ProbeLinkFolder(within, tree.R("via"));
        var blockProbe = ProbeLinkFolder(block, tree.R("via"));

        // Assert
        Assert.Equal(ignoresCase ? new[] { "read:REAL", "listed:f.txt", "written" } : Refused("OutsideRoots"), withinProbe);
        Assert.Equal(Refused("LinkRefused"), blockProbe);
    }

    /// <summary>
    ///     Validates that an absolute target spelled with the short (8.3) name of a folder of the root's path lands under
    ///     the root at Within, because the short name is the same folder: it is read, listed, and written through. Block
    ///     refuses the link. Skipped where short names are not a rule or are disabled.
    /// </summary>
    [Fact]
    public void FileScope_AbsoluteTarget_ShortNameOfRoot_LandsUnderRoot()
    {
        // Arrange: base/long-root-folder is the root and has a short name; its via link names the real folder by it
        Assert.SkipUnless(OperatingSystem.IsWindows(), "short (8.3) names are a Windows rule");
        using var tree = new TestTree();
        var root = Path.Join(tree.Base, "long-root-folder");
        Directory.CreateDirectory(Path.Join(root, "real"));
        File.WriteAllText(Path.Join(root, "real", "f.txt"), "REAL");
        var shortRoot = Path.Join(tree.Base, "LONG-R~1");
        Assert.SkipUnless(Directory.Exists(shortRoot), "8.3 short names are disabled");
        TestTree.CreateFolderLinkToLink(Path.Join(root, "via"), Path.Join(shortRoot, "real"));
        using var within = Scope.Contained(tree.Base, [root], LinkMode.Within);
        using var block = Scope.Contained(tree.Base, [root], LinkMode.Block);

        // Act
        var withinProbe = ProbeLinkFolder(within, Path.Join(root, "via"));
        var blockProbe = ProbeLinkFolder(block, Path.Join(root, "via"));

        // Assert
        Assert.Equal(new[] { "read:REAL", "listed:f.txt", "written" }, withinProbe);
        Assert.Equal(Refused("LinkRefused"), blockProbe);
        Assert.Equal("NEW", File.ReadAllText(Path.Join(root, "real", "new-via.txt")));
    }

    /// <summary>
    ///     Validates that a sibling whose name starts with the root's name is not under the root: a link whose absolute
    ///     target is the sibling ('root2' next to 'root') is refused at Within and nothing in the sibling is read, listed,
    ///     or changed, while a link whose target is a folder of the real root is accepted; Block refuses both links. A
    ///     comparison by identity tells the siblings apart as the old text comparison did (a pin on that outcome).
    /// </summary>
    [Fact]
    public void FileScope_AbsoluteTarget_SiblingWithRootNameAsPrefix_RefusedRealRootAccepted()
    {
        // Arrange: base/root2 is a sibling of root
        using var tree = new TestTree();
        tree.Write("real/f.txt", "REAL");
        var sibling = tree.Root + "2";
        Directory.CreateDirectory(sibling);
        File.WriteAllText(Path.Join(sibling, "f.txt"), TestTree.Secret);
        TestTree.CreateFolderLinkToLink(tree.R("to-sibling"), sibling);
        TestTree.CreateFolderLinkToLink(tree.R("to-real"), tree.R("real"));
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var siblingProbe = ProbeLinkFolder(within, tree.R("to-sibling"));
        var realProbe = ProbeLinkFolder(within, tree.R("to-real"));
        var blockSibling = ProbeLinkFolder(block, tree.R("to-sibling"));
        var blockReal = ProbeLinkFolder(block, tree.R("to-real"));

        // Assert
        Assert.Equal(Refused("OutsideRoots"), siblingProbe);
        Assert.Equal(new[] { "read:REAL", "listed:f.txt", "written" }, realProbe);
        Assert.Equal(Refused("LinkRefused"), blockSibling);
        Assert.Equal(Refused("LinkRefused"), blockReal);
        Assert.Equal(["f.txt"], Directory.GetFiles(sibling).Select(file => Path.GetFileName(file)));
    }

    /// <summary>
    ///     Validates that a target spelled with a trailing dot or a trailing space on a folder of the root's path does not
    ///     land under the root: such a name is not the root's name, so the link is refused at Within for the read, the
    ///     list, and the write, whatever the Win32 layer would make of it. Windows only (the names are an ordinary name
    ///     elsewhere).
    /// </summary>
    [Fact]
    public void FileScope_AbsoluteTarget_TrailingDotOrSpaceOnRootName_RefusedOutsideRoots()
    {
        // Arrange: root/via-dot and root/via-space name 'root.\real' and 'root \real'
        Assert.SkipUnless(OperatingSystem.IsWindows(), "trailing dots and spaces are a Windows rule");
        using var tree = new TestTree();
        tree.Write("real/f.txt", "REAL");
        TestTree.CreateFolderLinkToLink(tree.R("via-dot"), Path.Join(tree.Base, "root.", "real"));
        TestTree.CreateFolderLinkToLink(tree.R("via-space"), Path.Join(tree.Base, "root ", "real"));
        using var within = tree.OpenScope(LinkMode.Within);

        // Act
        var dot = ProbeLinkFolder(within, tree.R("via-dot"));
        var space = ProbeLinkFolder(within, tree.R("via-space"));

        // Assert
        Assert.Equal(Refused("OutsideRoots"), dot);
        Assert.Equal(Refused("OutsideRoots"), space);
        Assert.False(File.Exists(tree.R("real/new-via-dot.txt")));
        Assert.False(File.Exists(tree.R("real/new-via-space.txt")));
    }

    /// <summary>
    ///     Validates the extended and device forms of an absolute target (the forms a symbolic link stores), made with a
    ///     link whose stored text a test replaces: the extended form of the root's path and of an alias of the root land
    ///     under the root at Within, and the network, volume, and device forms are refused with the same fault as before
    ///     because they cannot be walked by names. Windows only (the prefixes are not special elsewhere).
    /// </summary>
    [Fact]
    public void FileScope_AbsoluteTarget_ExtendedAndDeviceForms_ExtendedLandsByIdentityOthersRefused()
    {
        // Arrange: root/via-* are junctions whose stored target a test replaces
        Assert.SkipUnless(OperatingSystem.IsWindows(), "extended-length and device prefixes are a Windows rule");
        using var tree = new TestTree();
        tree.Write("real/f.txt", "REAL");
        var aliasOfRoot = Path.Join(tree.Base, "alias-of-root");
        TestTree.CreateFolderLinkToLink(aliasOfRoot, tree.Root);
        var real = Path.Join(tree.Root, "real");
        var stored = new Dictionary<string, string>
        {
            ["via-extended"] = @"\\?\" + real,
            ["via-extended-alias"] = @"\\?\" + Path.Join(aliasOfRoot, "real"),
            ["via-nt-alias"] = @"\??\" + Path.Join(aliasOfRoot, "real"),
            ["via-unc"] = @"\\?\UNC\localhost\c$\root\real",
            ["via-volume"] = @"\\?\Volume{00000000-0000-0000-0000-000000000000}\root\real",
            ["via-device"] = @"\\.\" + real,
        };
        foreach (var name in stored.Keys)
        {
            TestTree.CreateFolderLinkToLink(tree.R(name), real);
        }

        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapReadLink = (name, target) => stored.TryGetValue(name, out var text) ? text : target,
        };
        using var within = tree.OpenScope(LinkMode.Within, primitives, useKernelFastPath: false);

        // Act
        var probes = stored.Keys.ToDictionary(name => name, name => ProbeLinkFolder(within, tree.R(name)));

        // Assert
        var landed = new[] { "read:REAL", "listed:f.txt", "written" };
        Assert.Equal(landed, probes["via-extended"]);
        Assert.Equal(landed, probes["via-extended-alias"]);
        Assert.Equal(landed, probes["via-nt-alias"]);
        Assert.Equal(Refused("OutsideRoots"), probes["via-unc"]);
        Assert.Equal(Refused("OutsideRoots"), probes["via-volume"]);
        Assert.Equal(Refused("OutsideRoots"), probes["via-device"]);
    }

    /// <summary>
    ///     Validates that the link limit covers the links the walk of an absolute target reads on its way (a chain of
    ///     aliases outside every root) together with the links the scope's walk follows: a chain of 39 aliases and the
    ///     link to it are 40 links and land under the root; a chain of 40 and the link to it are 41 and are refused, at
    ///     Within, with the refusal a target that cannot be walked gets.
    /// </summary>
    [Fact]
    public void FileScope_AbsoluteTarget_ChainOfAliases_LinkLimitOfFortyCoversTheWholeWalk()
    {
        foreach (var (length, expected) in new[] { (39, new[] { "read:REAL", "listed:f.txt", "written" }), (40, Refused("OutsideRoots")) })
        {
            // Arrange: alias-1 links to the root, alias-n to alias-(n-1); root/via links to the last alias's real folder
            using var tree = new TestTree();
            tree.Write("real/f.txt", "REAL");
            var previous = tree.Root;
            for (var index = 1; index <= length; index++)
            {
                var alias = Path.Join(tree.Base, $"alias-{index}");
                TestTree.CreateFolderLinkToLink(alias, previous);
                previous = alias;
            }

            TestTree.CreateFolderLinkToLink(tree.R("via"), Path.Join(previous, "real"));
            using var within = tree.OpenScope(LinkMode.Within);

            // Act
            var probe = ProbeLinkFolder(within, tree.R("via"));

            // Assert
            Assert.Equal(expected, probe);
        }
    }

    /// <summary>
    ///     Validates the write-through at the final name when the link's absolute target is spelled through an alias of the
    ///     root (the link is scripted at the name, so no privilege is needed): at Within the target under the root is
    ///     replaced and the link name stays, a target that is the sibling of the root named by a longer spelling is refused
    ///     and the sibling is not changed, and Block refuses the link naming it.
    /// </summary>
    [Fact]
    public void FileScope_WriteThroughLinkAtName_AbsoluteTargetByAlias_WithinWritesTargetSiblingRefusedBlockRefuses()
    {
        // Arrange: root/latest.txt is reported as a link to alias-of-root/real/v1.txt, root/other.txt to root2/v.txt
        using var tree = new TestTree();
        tree.Write("real/v1.txt", "V1");
        var aliasOfRoot = Path.Join(tree.Base, "alias-of-root");
        TestTree.CreateFolderLinkToLink(aliasOfRoot, tree.Root);
        var sibling = tree.Root + "2";
        Directory.CreateDirectory(sibling);
        File.WriteAllText(Path.Join(sibling, "v.txt"), "SIBLING");
        tree.Write("latest.txt", "LINK");
        tree.Write("other.txt", "LINK");
        var stored = new Dictionary<string, string>
        {
            ["latest.txt"] = Path.Join(aliasOfRoot, "real", "v1.txt"),
            ["other.txt"] = Path.Join(sibling, "v.txt"),
        };
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapStatChild = (name, metadata) => stored.ContainsKey(name) && metadata is not null ? metadata with { Kind = EntryKind.Link } : metadata,
            MapReadLink = (name, target) => stored.TryGetValue(name, out var text) ? text : target,
        };
        using var within = tree.OpenScope(LinkMode.Within, primitives, useKernelFastPath: false);
        using var block = tree.OpenScope(LinkMode.Block, primitives, useKernelFastPath: false);

        // Act
        var viaAlias = within.WriteOutcome("latest.txt", "V2");
        var viaSibling = within.WriteOutcome("other.txt", "V2");
        var blocked = block.TryWriteAllText("latest.txt", "V2", out var blockDecision);

        // Assert
        Assert.Equal("written", viaAlias);
        Assert.Equal("V2", File.ReadAllText(tree.R("real/v1.txt")));
        Assert.Equal("LINK", File.ReadAllText(tree.R("latest.txt")));
        Assert.Equal("refused:OutsideRoots", viaSibling);
        Assert.Equal("SIBLING", File.ReadAllText(Path.Join(sibling, "v.txt")));
        Assert.False(blocked);
        Assert.Equal(PathFault.LinkRefused, blockDecision.Fault);
        Assert.Equal("latest.txt", blockDecision.LinkPath);
    }

    /// <summary>
    ///     Validates the same write-through with a real symbolic link to a file whose absolute target is spelled through an
    ///     alias of the root (needs the symbolic-link privilege on Windows, where it is skipped without it; a run that
    ///     requires links fails instead): Within replaces the target under the root and the link stays, and a link to the
    ///     sibling 'root2' is refused and the sibling is not changed.
    /// </summary>
    [Fact]
    public void FileScope_WriteThroughSymbolicLink_AbsoluteTargetByAlias_WithinWritesTargetSiblingRefused()
    {
        // Arrange: root/latest.txt -> alias-of-root/real/v1.txt, root/other.txt -> root2/v.txt
        using var tree = new TestTree();
        Capability.RequireLink(tree.Scratch, LinkKind.SymbolicLinkFile);
        tree.Write("real/v1.txt", "V1");
        var aliasOfRoot = Path.Join(tree.Base, "alias-of-root");
        TestTree.CreateFolderLinkToLink(aliasOfRoot, tree.Root);
        var sibling = tree.Root + "2";
        Directory.CreateDirectory(sibling);
        File.WriteAllText(Path.Join(sibling, "v.txt"), "SIBLING");
        tree.SymbolicLink("latest.txt", Path.Join(aliasOfRoot, "real", "v1.txt"));
        tree.SymbolicLink("other.txt", Path.Join(sibling, "v.txt"));
        using var within = tree.OpenScope(LinkMode.Within);

        // Act
        var viaAlias = within.WriteOutcome("latest.txt", "V2");
        var read = within.Outcome("latest.txt");
        var viaSibling = within.WriteOutcome("other.txt", "V2");

        // Assert
        Assert.Equal("written", viaAlias);
        Assert.Equal("read:V2", read);
        Assert.Equal("V2", File.ReadAllText(tree.R("real/v1.txt")));
        Assert.NotNull(new FileInfo(tree.R("latest.txt")).LinkTarget);
        Assert.Equal("refused:OutsideRoots", viaSibling);
        Assert.Equal("SIBLING", File.ReadAllText(Path.Join(sibling, "v.txt")));
    }

    /// <summary>
    ///     Validates that when the folder at a root's path has been replaced by another folder after the scope was
    ///     created (the root was renamed away and a new folder took its name), an absolute target spelled with the root's
    ///     path never reaches the new folder: it names a folder that is not the root, so it lands nowhere, and the link is
    ///     refused (or, at worst, the held root's own file is read), never the impostor's. A pin on safety, which holds
    ///     for a text comparison too, because the real-path check also refuses. Skipped on Windows, where the held root
    ///     handle prevents renaming the folder.
    /// </summary>
    [Fact]
    public void FileScope_AbsoluteTarget_RootPathReplacedAfterCreation_NeverReadsTheNewFolder()
    {
        // Arrange: root/via -> <root>/real; then root is renamed away and a new folder named root holds another real/f.txt
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a held root handle prevents renaming the root folder on Windows");
        using var tree = new TestTree();
        tree.Write("real/f.txt", "HELD");
        TestTree.CreateFolderLinkToLink(tree.R("via"), tree.R("real"));
        using var within = tree.OpenScope(LinkMode.Within);
        Directory.Move(tree.Root, tree.Root + "-moved");
        Directory.CreateDirectory(Path.Join(tree.Root, "real"));
        File.WriteAllText(Path.Join(tree.Root, "real", "f.txt"), "OTHER");

        // Act
        var outcome = within.Outcome(tree.R("via/f.txt"));

        // Assert
        Assert.NotEqual("read:OTHER", outcome);
        Assert.Contains(outcome, new[] { "read:HELD", "refused:OutsideRoots" });
    }

    /// <summary>
    ///     Reads a file, lists the folder, and writes a file through a link to a folder, so one call covers the read, the
    ///     list, and the write-through paths of a scope.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="link">The full path of the link to a folder that holds 'f.txt'.</param>
    /// <returns>
    ///     The outcome of the read, the list (without the files that probes of other links wrote there, named 'new-*'),
    ///     and the write of 'new-{link name}.txt' ("NEW") below the link.
    /// </returns>
    private static string[] ProbeLinkFolder(Scope scope, string link) =>
    [
        scope.Outcome(Path.Join(link, "f.txt")),
        scope.TryList(link, out var listing, out var decision)
            ? "listed:" + string.Join(
                ",",
                listing.Select(entry => entry.Name).Where(name => !name.StartsWith("new-", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
            : "refused:" + decision.Fault,
        scope.WriteOutcome(Path.Join(link, $"new-{Path.GetFileName(link)}.txt"), "NEW"),
    ];

    /// <summary>
    ///     Describes the outcome of the three operations of <see cref="ProbeLinkFolder"/> when each is refused with one fault.
    /// </summary>
    /// <param name="fault">The fault.</param>
    /// <returns>The three outcomes.</returns>
    private static string[] Refused(string fault) => [$"refused:{fault}", $"refused:{fault}", $"refused:{fault}"];
}
