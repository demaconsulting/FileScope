namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of link-aware writes (the L7 issue, "Writes follow the scope's link mode at the final name"): what a
///     symbolic link or junction at the written name means at each level, and the hard-link rule for written names.
///     Through the public API only. Symbolic links to files need a privilege on Windows, where those tests are skipped
///     without it (a run that requires links fails instead); the junction test needs none.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates the three levels on a write at a symbolic link name: Block refuses it naming the link and changes
    ///     nothing, Within replaces the target under the root atomically and the link stays, and Follow (unchanged) replaces
    ///     the link name itself and leaves the target as it was.
    /// </summary>
    [Fact]
    public void FileScope_WriteThroughLink_PerLevel_BlockRefusesWithinReplacesTargetFollowReplacesName()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/latest.txt is a symbolic link to root/releases/v1.txt
            using var tree = new TestTree();
            tree.Write("releases/v1.txt", "V1");
            tree.SymbolicLink("latest.txt", tree.R("releases/v1.txt"));
            using var scope = tree.OpenScope(mode);

            // Act
            var written = scope.TryWriteAllText("latest.txt", "V2", out var decision);

            // Assert
            switch (mode)
            {
                case LinkMode.Block:
                    Assert.False(written);
                    Assert.Equal(PathFault.LinkRefused, decision.Fault);
                    Assert.Equal("latest.txt", decision.LinkPath);
                    Assert.Equal("V1", File.ReadAllText(tree.R("releases/v1.txt")));
                    Assert.NotNull(new FileInfo(tree.R("latest.txt")).LinkTarget);
                    break;
                case LinkMode.Within:
                    Assert.True(written);
                    Assert.Equal("V2", File.ReadAllText(tree.R("releases/v1.txt")));
                    Assert.NotNull(new FileInfo(tree.R("latest.txt")).LinkTarget);
                    break;
                default:
                    Assert.True(written);
                    Assert.Equal("V1", File.ReadAllText(tree.R("releases/v1.txt")));
                    Assert.Null(new FileInfo(tree.R("latest.txt")).LinkTarget);
                    Assert.Equal("V2", File.ReadAllText(tree.R("latest.txt")));
                    break;
            }

            Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
        }
    }

    /// <summary>
    ///     Validates that the Follow level is unchanged by link-aware writes (the owner's question about it is open): a
    ///     symbolic link to the outside at the written name is replaced as a name by every write form, and the file it
    ///     named is never written.
    /// </summary>
    [Fact]
    public void FileScope_FollowWrite_SymbolicLinkAtName_ReplacedAsNameTargetKept()
    {
        // Arrange: root/log.txt, root/out.txt and root/stream.txt are symbolic links to outside files
        using var tree = new TestTree();
        tree.SymbolicLink("log.txt", tree.O("f.txt"));
        tree.SymbolicLink("out.txt", tree.O("secret.txt"));
        tree.SymbolicLink("stream.txt", tree.O("f.txt"));
        var before = tree.OutsideSnapshot();
        using var scope = tree.OpenScope(LinkMode.Follow);

        // Act
        using (var log = scope.CreateOrReplace("log.txt"))
        {
            log.Write("LOG"u8);
        }

        scope.WriteAllText("out.txt", "OUT");
        scope.Write("stream.txt", stream => stream.Write("STREAM"u8));

        // Assert
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.All(new[] { "log.txt", "out.txt", "stream.txt" }, name => Assert.Null(new FileInfo(tree.R(name)).LinkTarget));
        Assert.Equal(["LOG", "OUT", "STREAM"], new[] { "log.txt", "out.txt", "stream.txt" }.Select(name => File.ReadAllText(tree.R(name))));
    }

    /// <summary>
    ///     Validates the contained levels with a link at the written name that no privilege is needed for (a junction on
    ///     Windows, a symbolic link to a folder elsewhere): Block refuses it naming the link, Within refuses a link to a
    ///     folder under the root as not a regular file and a link to the outside folder as outside the roots, and the
    ///     folders keep their files.
    /// </summary>
    [Fact]
    public void FileScope_ContainedWrite_FolderLinkAtName_BlockRefusesWithinRefusesTargetKind()
    {
        // Arrange: root/in links to root/real, root/out to the outside folder
        using var tree = new TestTree();
        tree.Write("real/keep.txt", "KEEP");
        tree.FolderLink("in", tree.R("real"));
        tree.FolderLink("out", tree.Outside);
        var before = tree.OutsideSnapshot();
        using var block = tree.OpenScope(LinkMode.Block);
        using var within = tree.OpenScope(LinkMode.Within);

        // Act
        var blockIn = block.TryWriteAllText("in", "X", out var blockInDecision);
        var withinIn = within.TryWriteAllText("in", "X", out var withinInDecision);
        var withinOut = within.TryWriteAllText("out", "X", out var withinOutDecision);

        // Assert
        Assert.False(blockIn);
        Assert.Equal(PathFault.LinkRefused, blockInDecision.Fault);
        Assert.Equal("in", blockInDecision.LinkPath);
        Assert.False(withinIn);
        Assert.Equal(PathFault.NotRegularFile, withinInDecision.Fault);
        Assert.False(withinOut);
        Assert.Equal(PathFault.OutsideRoots, withinOutDecision.Fault);
        Assert.Equal("KEEP", File.ReadAllText(tree.R("real/keep.txt")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that Within never writes a link's target outside the roots or into a file root, however it is
    ///     spelled: a link to an outside file, to a file of a file root, and through a folder link to the outside, are
    ///     refused (OutsideRoots, Denied, OutsideRoots) and no file outside changes; a dangling link whose folder is
    ///     missing is refused with NotFound and creates no folder.
    /// </summary>
    [Fact]
    public void FileScope_WithinWrite_LinkToOutsideFileRootOrMissingFolder_RefusedNothingChanged()
    {
        // Arrange: roots are root and the outside file secret.txt (a file root)
        using var tree = new TestTree();
        tree.SymbolicLink("to-outside", tree.O("f.txt"));
        tree.SymbolicLink("to-file-root", tree.O("secret.txt"));
        tree.SymbolicLink("dangling", tree.R("missing/deeper/new.txt"));
        tree.FolderLink("escape", tree.Outside);
        var before = tree.OutsideSnapshot();
        using var scope = tree.OpenScopeRoots(LinkMode.Within, [tree.Root, tree.O("secret.txt")]);

        // Act
        var outside = scope.TryWriteAllText("to-outside", "X", out var outsideDecision);
        var fileRoot = scope.TryWriteAllText("to-file-root", "X", out var fileRootDecision);
        var viaFolder = scope.TryWriteAllText("escape/f.txt", "X", out var viaFolderDecision);
        var dangling = scope.TryWriteAllText("dangling", "X", out var danglingDecision);

        // Assert
        Assert.False(outside);
        Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
        Assert.False(fileRoot);
        Assert.Equal(PathFault.Denied, fileRootDecision.Fault);
        Assert.False(viaFolder);
        Assert.Equal(PathFault.OutsideRoots, viaFolderDecision.Fault);
        Assert.False(dangling);
        Assert.Equal(PathFault.NotFound, danglingDecision.Fault);
        Assert.False(Directory.Exists(tree.R("missing")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that an exclusive creation never follows a link at any level: an existing link name, dangling or
    ///     not, is refused with Exists and nothing is created at its target.
    /// </summary>
    [Fact]
    public void FileScope_CreateNew_LinkAtName_ExistsAtEveryLevel()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/dangling is a symbolic link to a file that does not exist
            using var tree = new TestTree();
            tree.Folder("real");
            tree.SymbolicLink("dangling", tree.R("real/new.txt"));
            using var scope = tree.OpenScope(mode);

            // Act
            var created = scope.TryCreateNew("dangling", out var stream, out var decision);

            // Assert
            Assert.False(created);
            Assert.Null(stream);
            Assert.Equal(PathFault.Exists, decision.Fault);
            Assert.False(File.Exists(tree.R("real/new.txt")));
        }
    }
}
