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
    ///     Validates that every write form follows the link mode at the final name, not only TryWriteAllText (issue 55):
    ///     WriteFile, WriteAllText, Write with a callback, OpenWriteAtomic with a commit, and CreateOrReplace, in their
    ///     non-throwing forms, at a symbolic link whose target lies under the root. Block refuses each with LinkRefused
    ///     naming the link as written and changes nothing; Within writes through to the target, which is replaced in its
    ///     own folder, with the link left in place; Follow replaces the name and leaves the target as it was. No temporary
    ///     file is left behind.
    /// </summary>
    [Fact]
    public void FileScope_WriteForms_SymbolicLinkAtName_EveryFormFollowsTheLevel()
    {
        // Arrange: every form of a write, each returning the decision it got
        (string Name, Func<Scope, PathDecision> Run)[] forms =
        [
            ("TryWriteFile", scope => { scope.TryWriteFile("latest.txt", "NEW"u8, out var decision); return decision; }),
            ("TryWriteAllText", scope => { scope.TryWriteAllText("latest.txt", "NEW", out var decision); return decision; }),
            ("TryWrite", scope => { scope.TryWrite("latest.txt", stream => stream.Write("NEW"u8), out var decision); return decision; }),
            ("TryOpenWriteAtomic", scope =>
            {
                if (scope.TryOpenWriteAtomic("latest.txt", out var stream, out var decision))
                {
                    using (stream)
                    {
                        stream.Write("NEW"u8);
                        stream.Commit();
                    }
                }

                return decision;
            }),
            ("TryCreateOrReplace", scope =>
            {
                if (scope.TryCreateOrReplace("latest.txt", out var stream, out var decision))
                {
                    using (stream)
                    {
                        stream.Write("NEW"u8);
                    }
                }

                return decision;
            }),
        ];

        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var (name, run) in forms)
            {
                // Arrange: root/latest.txt is a symbolic link to root/releases/v1.txt
                using var tree = new TestTree();
                tree.Write("releases/v1.txt", "V1");
                tree.SymbolicLink("latest.txt", tree.R("releases/v1.txt"));
                using var scope = tree.OpenScope(mode);
                var label = $"{mode}/{name}";

                // Act
                var decision = run(scope);

                // Assert
                var link = new FileInfo(tree.R("latest.txt")).LinkTarget;
                switch (mode)
                {
                    case LinkMode.Block:
                        Assert.False(decision.IsAllowed, label);
                        Assert.Equal(PathFault.LinkRefused, decision.Fault);
                        Assert.Equal("latest.txt", decision.LinkPath);
                        Assert.Equal("V1", File.ReadAllText(tree.R("releases/v1.txt")));
                        Assert.NotNull(link);
                        break;
                    case LinkMode.Within:
                        Assert.True(decision.IsAllowed, label + " " + decision.Message);
                        Assert.Equal("NEW", File.ReadAllText(tree.R("releases/v1.txt")));
                        Assert.NotNull(link);
                        break;
                    default:
                        Assert.True(decision.IsAllowed, label + " " + decision.Message);
                        Assert.Equal("V1", File.ReadAllText(tree.R("releases/v1.txt")));
                        Assert.Null(link);
                        Assert.Equal("NEW", File.ReadAllText(tree.R("latest.txt")));
                        break;
                }

                Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
            }
        }
    }

    /// <summary>
    ///     Validates that the Follow level is unchanged by link-aware writes (the owner decided on 2026-12-29 that Follow
    ///     keeps replacing the name and never writes through it): a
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

    /// <summary>
    ///     Validates that an exclusive creation never follows anything and refuses any existing entry with Exists at every
    ///     level, whatever the entry is and whatever the options: a link to a folder inside the root, a link to the
    ///     outside folder, a dangling link to a folder (made by removing the folder after the link was made), and a
    ///     hard-linked file (the option that allows hard links changes nothing). Nothing is created at a dangling link's
    ///     target and nothing outside changes. Needs no privilege on Windows (junctions and hard links).
    /// </summary>
    [Fact]
    public void FileScope_CreateNew_FolderLinkDanglingFolderLinkAndHardLink_ExistsAtEveryLevel()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var allow in new[] { false, true })
            {
                // Arrange: three folder links (one dangling) and a second name of an outside file
                using var tree = new TestTree();
                tree.Write("real/keep.txt", "KEEP");
                tree.FolderLink("inside", tree.R("real"));
                tree.FolderLink("outside", tree.Outside);
                Directory.CreateDirectory(tree.R("gone"));
                tree.FolderLink("dangling", tree.R("gone"));
                Directory.Delete(tree.R("gone"));
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                var before = tree.OutsideSnapshot();
                using var scope = tree.OpenScope(mode, allowHardLinks: allow);

                // Act
                var outcomes = new[] { "inside", "outside", "dangling", "hl.txt" }.Select(name => CreateOutcome(scope, name)).ToList();

                // Assert
                var label = $"{mode}/allow={allow}";
                Assert.Equal(["refused:Exists", "refused:Exists", "refused:Exists", "refused:Exists"], outcomes);
                Assert.False(Directory.Exists(tree.R("gone")), label);
                Assert.Equal("KEEP", File.ReadAllText(tree.R("real/keep.txt")));
                Assert.Equal(TestTree.Secret, File.ReadAllText(tree.R("hl.txt")));
                Assert.Equal(before, tree.OutsideSnapshot());
                Assert.NotNull(new DirectoryInfo(tree.R("inside")).LinkTarget);
            }
        }
    }

    /// <summary>
    ///     Validates that an exclusive creation at a name that is a symbolic link to a file, inside the root, outside
    ///     every root, or dangling, is refused with Exists at every level, never writes through the link, and creates
    ///     nothing at a dangling link's target. Symbolic links to files need a privilege on Windows: the test is skipped
    ///     there without it (and fails where links are required, as in CI).
    /// </summary>
    [Fact]
    public void FileScope_CreateNew_SymbolicLinkToFile_ExistsAtEveryLevel()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: links to an inside file, an outside file, and a file that does not exist
            using var tree = new TestTree();
            tree.Write("real.txt", "REAL");
            tree.Folder("real-folder");
            tree.SymbolicLink("to-inside", tree.R("real.txt"));
            tree.SymbolicLink("to-outside", tree.O("secret.txt"));
            tree.SymbolicLink("dangling", tree.R("real-folder/new.txt"));
            var before = tree.OutsideSnapshot();
            using var scope = tree.OpenScope(mode);

            // Act
            var outcomes = new[] { "to-inside", "to-outside", "dangling" }.Select(name => CreateOutcome(scope, name)).ToList();

            // Assert
            Assert.Equal(["refused:Exists", "refused:Exists", "refused:Exists"], outcomes);
            Assert.Equal("REAL", File.ReadAllText(tree.R("real.txt")));
            Assert.False(File.Exists(tree.R("real-folder/new.txt")));
            Assert.Equal(before, tree.OutsideSnapshot());
            Assert.All(new[] { "to-inside", "to-outside", "dangling" }, name => Assert.NotNull(new FileInfo(tree.R(name)).LinkTarget));
        }
    }

    /// <summary>
    ///     Validates that a write through a link whose target is a hard-linked file obeys the rule of a written name: at
    ///     Within it is refused with HardLinkRefused unless the scope allows hard links, and with that option the target's
    ///     name is replaced (copy on write: the other name keeps the old content) and the link stays; at Block the link
    ///     itself is refused first, whatever the option, because the link rule of the name comes before the target's rule.
    ///     Needs a symbolic link to a file (skipped on Windows without the privilege, failed where links are required).
    /// </summary>
    [Fact]
    public void FileScope_WithinWrite_LinkToHardLinkedTarget_RefusedUnlessAllowedThenNameReplaced()
    {
        foreach (var allow in new[] { false, true })
        {
            // Arrange: root/via -> root/real.txt, which has a second name root/other.txt
            using var tree = new TestTree();
            tree.Write("real.txt", "OLD");
            tree.HardLink("other.txt", tree.R("real.txt"));
            tree.SymbolicLink("via", tree.R("real.txt"));
            using var within = tree.OpenScope(LinkMode.Within, allowHardLinks: allow);
            using var block = tree.OpenScope(LinkMode.Block, allowHardLinks: allow);

            // Act
            var blockOutcome = block.WriteOutcome("via", "NEW");
            var withinOutcome = within.WriteOutcome("via", "NEW");

            // Assert
            Assert.Equal("refused:LinkRefused", blockOutcome);
            Assert.Equal(allow ? "written" : "refused:HardLinkRefused", withinOutcome);
            Assert.Equal(allow ? "NEW" : "OLD", File.ReadAllText(tree.R("real.txt")));
            Assert.Equal("OLD", File.ReadAllText(tree.R("other.txt")));
            Assert.NotNull(new FileInfo(tree.R("via")).LinkTarget);
        }
    }

    /// <summary>
    ///     Validates that the target of a write through a link must be under a root of the same scope and that scope must
    ///     not be read-only (there is no per-root write flag): a read-only scope refuses even a target under its own
    ///     folder root, with Denied, and a target that is a root of another scope only is outside this scope's roots.
    ///     Needs a symbolic link to a file (skipped on Windows without the privilege, failed where links are required).
    /// </summary>
    [Fact]
    public void FileScope_WithinWrite_ReadOnlyScopeOrTargetUnderAnotherScopesRoot_Refused()
    {
        // Arrange: root/in -> root/real.txt, root/to-other -> outside/f.txt, which only the other scope has as a root
        using var tree = new TestTree();
        tree.Write("real.txt", "OLD");
        tree.SymbolicLink("in", tree.R("real.txt"));
        tree.SymbolicLink("to-other", tree.O("f.txt"));
        using var readOnly = tree.OpenScope(LinkMode.Within, readOnly: true);
        using var within = tree.OpenScope(LinkMode.Within);
        using var other = tree.OpenScopeRoots(LinkMode.Within, [tree.Outside]);

        // Act
        var readOnlyOutcome = readOnly.WriteOutcome("in", "NEW");
        var otherOutcome = within.WriteOutcome("to-other", "NEW");
        var untouched = File.ReadAllText(tree.O("f.txt"));
        var ownRoot = other.WriteOutcome(tree.O("f.txt"), "OTHER");
        var allowed = within.WriteOutcome("in", "NEW");

        // Assert
        Assert.Equal("refused:Denied", readOnlyOutcome);
        Assert.Equal("refused:OutsideRoots", otherOutcome);
        Assert.Equal(TestTree.Secret, untouched);
        Assert.Equal("written", ownRoot);
        Assert.Equal("OTHER", File.ReadAllText(tree.O("f.txt")));
        Assert.Equal("written", allowed);
        Assert.Equal("NEW", File.ReadAllText(tree.R("real.txt")));
    }

    /// <summary>
    ///     Validates the fixed order in which a write or an exclusive creation reports several faults at once: the
    ///     read-only gate before the walk, the first fault of the walk before the rule of the final name and before the
    ///     operation's own check, the final-name rule (a hard-linked name) when the walk is clean, and Exists last.
    ///     Through folder links and hard links, so it needs no privilege (a Windows-only part checks that a reserved
    ///     device name is judged after the walk).
    /// </summary>
    [Fact]
    public void FileScope_WriteFaults_SeveralAtOnce_FirstInFixedOrderReported()
    {
        // Arrange: root/esc is a link to the outside folder, which holds secret.txt, also a second name root/hl.txt
        using var tree = new TestTree();
        tree.FolderLink("esc", tree.Outside);
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        tree.Write("existing.txt");
        var before = tree.OutsideSnapshot();
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);
        using var readOnlyWithin = tree.OpenScope(LinkMode.Within, readOnly: true);
        using var readOnlyBlock = tree.OpenScope(LinkMode.Block, readOnly: true);

        // Act
        var gate = new[] { readOnlyWithin, readOnlyBlock }.Select(scope => scope.WriteOutcome("esc/secret.txt", "X")).ToList();
        var lexical = readOnlyWithin.WriteOutcome("../outside/new.txt", "X");
        var walkThenName = new[] { within, block }.Select(scope => scope.WriteOutcome("esc/secret.txt", "X")).ToList();
        var nameWhenWalkIsClean = new[] { within, block }.Select(scope => scope.WriteOutcome("hl.txt", "X")).ToList();
        var walkThenExists = new[] { within, block }.Select(scope => CreateOutcome(scope, "esc/secret.txt")).ToList();
        var existsWhenWalkIsClean = new[] { within, block }.Select(scope => CreateOutcome(scope, "existing.txt")).ToList();
        var reserved = block.WriteOutcome("esc/CON", "X");
        var reservedAlone = block.WriteOutcome("CON", "X");

        // Assert
        Assert.Equal(["refused:Denied", "refused:Denied"], gate);
        Assert.Equal("refused:OutsideRoots", lexical);
        Assert.Equal(["refused:OutsideRoots", "refused:LinkRefused"], walkThenName);
        Assert.Equal(["refused:HardLinkRefused", "refused:HardLinkRefused"], nameWhenWalkIsClean);
        Assert.Equal(["refused:OutsideRoots", "refused:LinkRefused"], walkThenExists);
        Assert.Equal(["refused:Exists", "refused:Exists"], existsWhenWalkIsClean);
        Assert.Equal(before, tree.OutsideSnapshot());

        // A reserved device name is a Windows rule: judged after the walk, so a link on the way is reported first
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal("refused:LinkRefused", reserved);
            Assert.Equal("refused:ReservedName", reservedAlone);
        }
    }

    /// <summary>
    ///     Validates that at the follow level a folder link on the way still leads a write outside: the promise of that
    ///     level, never to write through a link, holds for the final name only (the name is replaced, the target kept),
    ///     while a folder link on the way is followed like any path; the contained levels refuse the same path.
    /// </summary>
    [Fact]
    public void FileScope_FollowWrite_FolderLinkOnTheWay_WritesOutsideWhileContainedLevelsRefuse()
    {
        // Arrange: root/esc is a link to the outside folder
        using var tree = new TestTree();
        tree.FolderLink("esc", tree.Outside);
        using var follow = tree.OpenScope(LinkMode.Follow);
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var contained = new[] { within.WriteOutcome("esc/new.txt", "X"), block.WriteOutcome("esc/new.txt", "X") };
        var existedBefore = File.Exists(tree.O("new.txt"));
        var followed = follow.WriteOutcome("esc/new.txt", "FOLLOWED");

        // Assert
        Assert.Equal(["refused:OutsideRoots", "refused:LinkRefused"], contained);
        Assert.False(existedBefore);
        Assert.Equal("written", followed);
        Assert.Equal("FOLLOWED", File.ReadAllText(tree.O("new.txt")));
    }

    /// <summary>
    ///     Validates that Check stays lexical for a write, through the public API: a name that is a link and a hard-linked
    ///     name are allowed by Check at every contained level even where the write itself is refused (the block mode
    ///     refuses the link, with the file system consulted only by the write), and Check refuses what needs no I/O (a
    ///     read-only scope), so an allowed check is not a promise.
    /// </summary>
    [Fact]
    public void FileScope_Check_WriteToLinkAndHardLinkName_LexicalOnlyAllowed()
    {
        // Arrange: root/lnk is a link to the outside folder, root/hl.txt is a second name of an outside file
        using var tree = new TestTree();
        tree.FolderLink("lnk", tree.Outside);
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        using var block = tree.OpenScope(LinkMode.Block);
        using var within = tree.OpenScope(LinkMode.Within);
        using var readOnly = tree.OpenScope(LinkMode.Block, readOnly: true);

        // Act
        var checks = new[] { block, within }
            .SelectMany(scope => new[] { "lnk", "hl.txt" }.Select(name => scope.Check(name, ScopeAccess.Write)))
            .ToList();
        var blockLink = block.WriteOutcome("lnk", "X");
        var blockHardLink = block.WriteOutcome("hl.txt", "X");

        // Assert
        Assert.All(checks, decision => Assert.True(decision.IsAllowed));
        Assert.Equal("refused:LinkRefused", blockLink);
        Assert.Equal("refused:HardLinkRefused", blockHardLink);
        Assert.Equal(PathFault.Denied, readOnly.Check("lnk", ScopeAccess.Write).Fault);
        Assert.Equal(TestTree.Secret, File.ReadAllText(tree.O("secret.txt")));
    }

    /// <summary>
    ///     Creates a file exclusively through a scope, returning "created" or the refusal fault.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="path">The path as written.</param>
    /// <returns>"created" when allowed (the stream is closed), otherwise "refused:{fault}".</returns>
    private static string CreateOutcome(Scope scope, string path)
    {
        if (!scope.TryCreateNew(path, out var stream, out var decision))
        {
            return "refused:" + decision.Fault;
        }

        stream.Dispose();
        return "created";
    }
}
