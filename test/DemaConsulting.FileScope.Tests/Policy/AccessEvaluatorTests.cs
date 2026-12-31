namespace DemaConsulting.FileScope.Tests.Policy;

/// <summary>
///     Unit tests of the AccessEvaluator unit: decisions on written paths, met links, and opened-entry facts, using
///     scripted primitives so every rule is exercised without the file system.
/// </summary>
public class AccessEvaluatorTests
{
    /// <summary>The facts of a local regular file with one link.</summary>
    private static readonly EntryFacts File1 = new(EntryKind.File, 1, new FileIdentity(1, 2), FileSystemLocality.Local);

    /// <summary>
    ///     Validates that device, drive-relative, root-relative, and stream forms are refused in every mode.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckWritten_RefusedForms_EveryMode()
    {
        // Arrange: Windows rules, a follow scope and a block scope
        using var follow = Open(LinkMode.Follow, PathRules.Windows, @"C:\root");
        using var block = Open(LinkMode.Block, PathRules.Windows, @"C:\root");
        var cases = new (string Path, PathFault Fault)[]
        {
            (@"\\.\COM1", PathFault.DeviceNamespace), ("C:x", PathFault.DriveRelative), (@"\x", PathFault.RootRelative),
            ("f.txt:secret", PathFault.AlternateStream),
        };

        // Act / Assert
        Assert.Multiple(cases.SelectMany(c => new[] { follow, block }.Select(scope => (Action)(() =>
            Assert.Equal(c.Fault, Check(scope, c.Path).Fault)))).ToArray());
    }

    /// <summary>
    ///     Validates that a written path with a component that does not satisfy the native name contract is refused in
    ///     every mode, before any deny pattern could be matched against it: an over-long name is TooLong (a name that the
    ///     native call would truncate to a denied prefix must never reach it), and a name with a character that the rules
    ///     of the platform never allow, or an unpaired surrogate on Linux and macOS, is InvalidName.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckWritten_ComponentContract_RefusedInEveryMode()
    {
        // Arrange: Windows rules and POSIX rules, every link mode
        var overlongWindows = "secrets.txt" + new string('x', 32768);
        var modes = new[] { LinkMode.Follow, LinkMode.Within, LinkMode.Block };
        var windows = modes.Select(mode => Open(mode, PathRules.Windows, @"C:\root")).ToList();
        var posix = modes.Select(mode => Open(mode, PathRules.Posix, "/root")).ToList();
        try
        {
            // Act / Assert
            Assert.Multiple(windows.SelectMany(scope => new (string Path, PathFault Fault)[]
            {
                ("docs\\" + overlongWindows, PathFault.TooLong),
                ("docs/" + new string('a', 256), PathFault.TooLong),
                ("docs/a*b", PathFault.InvalidName),
                ("docs/a?b.txt", PathFault.InvalidName),
                ("docs/a<b", PathFault.InvalidName),
            }.Select(c => (Action)(() =>
                Assert.True(c.Fault == Check(scope, c.Path).Fault, c.Path.Length > 40 ? c.Path[..40] : c.Path))))
                .Concat(posix.SelectMany(scope => new (string Path, PathFault Fault)[]
                {
                    ("docs/" + new string('a', 256), PathFault.TooLong),
                    ("docs/" + new string('\u00E9', 128), PathFault.TooLong),
                    ("docs/a\uD800b", PathFault.InvalidName),
                }.Select(c => (Action)(() => Assert.Equal(c.Fault, Check(scope, c.Path).Fault)))))
                .ToArray());

            // Assert: a name at the limit, and '.' and '..' components, are not refused by the contract
            Assert.All(windows.Concat(posix), scope => Assert.True(Check(scope, "docs/" + new string('a', 255)).IsAllowed));
            Assert.All(windows.Concat(posix), scope => Assert.True(Check(scope, "docs/./a/../b").IsAllowed));
        }
        finally
        {
            foreach (var scope in windows.Concat(posix))
            {
                scope.Dispose();
            }
        }
    }

    /// <summary>
    ///     Validates the one exception of the name contract in the policy: with deny patterns, a name that has no
    ///     normalized form is refused with Denied and the unnormalizable hint (the decision every deny decision reaches
    ///     for it, issue 44), where the contract alone would say InvalidName; every other violation keeps the contract's
    ///     fault, and a name that satisfies the contract is allowed.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckName_UnnormalizableNameWithDenyPatterns_DeniedWithHint()
    {
        // Arrange: POSIX rules, a scope with deny patterns and one without
        using var tree = new TestTree();
        using var denying = OpenDenying(tree, LinkMode.Within, [tree.Root], ["**/.git"]);
        using var plain = OpenOnTree(tree, LinkMode.Within, [tree.Root]);
        var posix = new ScriptedPrimitives { Rules = PathRules.Posix };
        posix.Existing.Add("/root");
        using var posixRoots = RootSet.Open(posix, "/root", ["/root"], LinkMode.Within, false);
        var posixDenying = new AccessEvaluator(posixRoots, deny: DenyRules.Create(["**/.git"], posixRoots.Rules));
        var posixPlain = new AccessEvaluator(posixRoots);

        // Act
        var unnormalizable = posixDenying.CheckName("a\uD800b", "docs/a?b");
        var withoutPatterns = posixPlain.CheckName("a\uD800b", "docs/a?b");
        var overlong = posixDenying.CheckName(new string('a', 256), "docs/long");
        var invalid = posixDenying.CheckName("a\0b", "docs/nul");
        var fine = posixDenying.CheckName("a.txt", "docs/a.txt");

        // Assert
        Assert.Equal(PathFault.Denied, unnormalizable.Fault);
        Assert.Equal(DenyRules.UnnormalizableHint, unnormalizable.Hint);
        Assert.Equal(PathFault.InvalidName, withoutPatterns.Fault);
        Assert.Equal(PathFault.TooLong, overlong.Fault);
        Assert.Equal(PathFault.InvalidName, invalid.Fault);
        Assert.True(fine.IsAllowed);
        Assert.True(denying.Evaluator.CheckName("ordinary", "ordinary").IsAllowed);
        Assert.True(plain.Evaluator.CheckName("ordinary", "ordinary").IsAllowed);
    }

    /// <summary>
    ///     Validates that short names and trailing dots or spaces are refused in the contained modes only.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckWritten_NameHazards_ContainedOnly()
    {
        // Arrange
        using var follow = Open(LinkMode.Follow, PathRules.Windows, @"C:\root");
        using var within = Open(LinkMode.Within, PathRules.Windows, @"C:\root");

        // Act / Assert
        Assert.Equal(PathFault.ShortName, Check(within, @"PROGRA~1\x").Fault);
        Assert.Equal(PathFault.InvalidName, Check(within, "file.").Fault);
        Assert.True(Check(follow, @"PROGRA~1\x").IsAllowed);
    }

    /// <summary>
    ///     Validates that a written path that resolves outside every root is refused in the contained modes.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckWritten_OutsideRoots_Refused()
    {
        // Arrange
        using var block = Open(LinkMode.Block, PathRules.Posix, "/root");

        // Act / Assert
        Assert.Equal(PathFault.OutsideRoots, Check(block, "../other/x").Fault);
        Assert.Equal(PathFault.OutsideRoots, Check(block, "/etc/passwd").Fault);
        Assert.True(Check(block, "a/../b").IsAllowed);
    }

    /// <summary>
    ///     Validates that a written network path is refused unless it is under a root that was accepted with reduced
    ///     guarantees (a network root exists only with the opt-in).
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckWritten_NetworkPath_NeedsRootAcceptedWithReducedGuarantees()
    {
        // Arrange: a local root, and a network root accepted with reduced guarantees
        var primitives = new ScriptedPrimitives { Rules = PathRules.Windows, Walkable = true };
        primitives.Existing.UnionWith([@"C:\", @"C:\root", @"\\server\share", @"\\server\share\"]);
        using var roots = RootSet.Open(primitives, @"C:\root", [@"C:\root", @"\\server\share"], LinkMode.Within, acceptReducedGuarantees: true);
        var evaluator = new AccessEvaluator(roots);
        using var local = Open(LinkMode.Within, PathRules.Windows, @"C:\root");

        // Act / Assert
        Assert.True(Check(evaluator, @"\\server\share\a.txt").IsAllowed);
        Assert.Equal(PathFault.NetworkRefused, Check(evaluator, @"\\other\share\a.txt").Fault);
        Assert.Equal(PathFault.NetworkRefused, Check(local, @"\\server\share\a.txt").Fault);
    }

    /// <summary>
    ///     Validates that the opened entry's kind must match the intent.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_KindMismatch_Refused()
    {
        // Arrange
        using var follow = Open(LinkMode.Follow, PathRules.Posix, "/root");
        var folder = new EntryFacts(EntryKind.Folder, 1, new FileIdentity(1, 1), FileSystemLocality.Local);
        var pipe = new EntryFacts(EntryKind.Other, 1, new FileIdentity(1, 3), FileSystemLocality.Local);

        // Act / Assert
        Assert.Equal(PathFault.NotRegularFile, follow.CheckOpened(folder, null, null, null, OpenIntent.ReadFile, "d").Fault);
        Assert.Equal(PathFault.NotRegularFile, follow.CheckOpened(pipe, null, null, null, OpenIntent.WriteFile, "p").Fault);
        Assert.Equal(PathFault.NotFound, follow.CheckOpened(File1, null, null, null, OpenIntent.ReadFolder, "f").Fault);
        Assert.True(follow.CheckOpened(pipe, null, null, null, OpenIntent.Facts, "p").IsAllowed);
    }

    /// <summary>
    ///     Validates that an opened entry whose real path is outside every root is refused, and one under a root is
    ///     allowed.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_RealPath_OutsideRefused()
    {
        // Arrange
        using var within = Open(LinkMode.Within, PathRules.Posix, "/root");

        // Act / Assert
        Assert.Equal(PathFault.OutsideRoots, within.CheckOpened(File1, "/elsewhere/f.txt", null, null, OpenIntent.ReadFile, "f.txt").Fault);
        Assert.True(within.CheckOpened(File1, "/root/f.txt", null, null, OpenIntent.ReadFile, "f.txt").IsAllowed);
    }

    /// <summary>
    ///     Validates that the contained modes refuse an opened entry whose real path could not be determined, because
    ///     containment can then not be verified, while the follow mode allows it.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_RealPathUnavailable_RefusedChanged()
    {
        // Arrange
        using var follow = Open(LinkMode.Follow, PathRules.Posix, "/root");
        using var within = Open(LinkMode.Within, PathRules.Posix, "/root");
        using var block = Open(LinkMode.Block, PathRules.Posix, "/root");

        // Act
        var followDecision = follow.CheckOpened(File1, null, null, null, OpenIntent.ReadFile, "f.txt");
        var withinDecision = within.CheckOpened(File1, null, null, null, OpenIntent.ReadFile, "f.txt");
        var blockDecision = block.CheckOpened(File1, null, block.Roots.Roots[0], ["f.txt"], OpenIntent.ReadFile, "f.txt");

        // Assert
        Assert.True(followDecision.IsAllowed);
        Assert.Equal(PathFault.Changed, withinDecision.Fault);
        Assert.Equal(PathFault.Changed, blockDecision.Fault);
    }

    /// <summary>
    ///     Validates that the contained modes refuse an opened entry whose opened name was removed (marked removed, or
    ///     with no link left) as changed, while the follow mode allows it.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_NameRemoved_RefusedChanged()
    {
        // Arrange
        using var follow = Open(LinkMode.Follow, PathRules.Posix, "/root");
        using var within = Open(LinkMode.Within, PathRules.Posix, "/root");
        using var block = Open(LinkMode.Block, PathRules.Posix, "/root");
        var removed = File1 with { NameRemoved = true };
        var noLink = File1 with { LinkCount = 0 };

        // Act / Assert
        Assert.True(follow.CheckOpened(removed, "/root/f.txt", null, null, OpenIntent.ReadFile, "f.txt").IsAllowed);
        Assert.Equal(PathFault.Changed, within.CheckOpened(removed, "/root/f.txt", null, null, OpenIntent.ReadFile, "f.txt").Fault);
        Assert.Equal(PathFault.Changed, within.CheckOpened(noLink, "/root/f.txt", null, null, OpenIntent.ReadFile, "f.txt").Fault);
        Assert.Equal(
            PathFault.Changed,
            block.CheckOpened(removed, "/root/f.txt", block.Roots.Roots[0], ["f.txt"], OpenIntent.ReadFile, "f.txt").Fault);
    }

    /// <summary>
    ///     Validates that two observations of one handle that differ in kind, identity, link count, or change stamp
    ///     are refused as changed in the contained modes, and that equal observations, or any observations in the
    ///     follow mode, are allowed.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckUnchanged_FactsDiffer_RefusedChanged()
    {
        // Arrange
        using var follow = Open(LinkMode.Follow, PathRules.Posix, "/root");
        using var within = Open(LinkMode.Within, PathRules.Posix, "/root");
        var differing = new[]
        {
            File1 with { Kind = EntryKind.Folder },
            File1 with { Identity = new FileIdentity(1, 3) },
            File1 with { LinkCount = 2 },
            File1 with { ChangeStamp = 1 },
        };

        // Act / Assert
        Assert.All(differing, second => Assert.Equal(PathFault.Changed, within.Evaluator.CheckUnchanged(File1, second, "f.txt").Fault));
        Assert.True(within.Evaluator.CheckUnchanged(File1, new EntryFacts(EntryKind.File, 1, new FileIdentity(1, 2), FileSystemLocality.Local), "f.txt").IsAllowed);
        Assert.All(differing, second => Assert.True(follow.Evaluator.CheckUnchanged(File1, second, "f.txt").IsAllowed));
    }

    /// <summary>
    ///     Validates that only a contained decision on a single-link regular file read, rewritten, or queried for its
    ///     facts, with hard links not allowed, relies on its link count of one.
    /// </summary>
    [Fact]
    public void AccessEvaluator_ReliesOnSingleLink_SingleLinkFileInContainedMode_True()
    {
        // Arrange
        using var follow = Open(LinkMode.Follow, PathRules.Posix, "/root");
        using var within = Open(LinkMode.Within, PathRules.Posix, "/root");
        var allowing = new AccessEvaluator(within.Roots, allowHardLinks: true);
        var folder = new EntryFacts(EntryKind.Folder, 1, new FileIdentity(1, 1), FileSystemLocality.Local);

        // Act / Assert: relied on for reading, rewriting, and querying a single-link file in a contained mode
        Assert.True(within.Evaluator.ReliesOnSingleLink(File1, OpenIntent.ReadFile));
        Assert.True(within.Evaluator.ReliesOnSingleLink(File1, OpenIntent.WriteFile));
        Assert.True(within.Evaluator.ReliesOnSingleLink(File1, OpenIntent.Facts));

        // Not relied on for other kinds, intents, link counts, modes, or when hard links are allowed
        Assert.False(within.Evaluator.ReliesOnSingleLink(folder, OpenIntent.ReadFolder));
        Assert.False(within.Evaluator.ReliesOnSingleLink(folder, OpenIntent.Facts));
        Assert.False(within.Evaluator.ReliesOnSingleLink(File1 with { LinkCount = 2 }, OpenIntent.ReadFile));
        Assert.False(follow.Evaluator.ReliesOnSingleLink(File1, OpenIntent.ReadFile));
        Assert.False(allowing.ReliesOnSingleLink(File1, OpenIntent.ReadFile));
    }

    /// <summary>
    ///     Validates that a file with more than one hard link is refused for reading and rewriting unless allowed.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_HardLink_RefusedUnlessAllowed()
    {
        // Arrange
        using var block = Open(LinkMode.Block, PathRules.Posix, "/root");
        var allowing = new AccessEvaluator(block.Roots, allowHardLinks: true);
        var linked = File1 with { LinkCount = 2 };

        // Act / Assert
        Assert.Equal(PathFault.HardLinkRefused, block.CheckOpened(linked, "/root/f", null, null, OpenIntent.ReadFile, "f").Fault);
        Assert.Equal(PathFault.HardLinkRefused, block.CheckOpened(linked, "/root/f", null, null, OpenIntent.WriteFile, "f").Fault);
        Assert.True(allowing.CheckOpened(linked, "/root/f", null, null, OpenIntent.ReadFile, "f").IsAllowed);
    }

    /// <summary>
    ///     Validates that a file with more than one hard link is refused for a query of its facts (metadata and
    ///     existence) in the contained modes unless allowed, because its metadata is that of a file that may lie outside
    ///     every root, and that the follow mode and a hard-linked folder entry are not affected.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_HardLinkFacts_RefusedUnlessAllowed()
    {
        // Arrange
        using var follow = Open(LinkMode.Follow, PathRules.Posix, "/root");
        using var within = Open(LinkMode.Within, PathRules.Posix, "/root");
        using var block = Open(LinkMode.Block, PathRules.Posix, "/root");
        var allowing = new AccessEvaluator(block.Roots, allowHardLinks: true);
        var linked = File1 with { LinkCount = 2 };
        var folder = new EntryFacts(EntryKind.Folder, 3, new FileIdentity(1, 1), FileSystemLocality.Local);

        // Act
        var withinDecision = within.CheckOpened(linked, "/root/f", null, null, OpenIntent.Facts, "f");
        var blockDecision = block.CheckOpened(linked, "/root/f", null, null, OpenIntent.Facts, "f");
        var allowedDecision = allowing.CheckOpened(linked, "/root/f", null, null, OpenIntent.Facts, "f");
        var followDecision = follow.CheckOpened(linked, "/root/f", null, null, OpenIntent.Facts, "f");
        var folderDecision = block.CheckOpened(folder, "/root/d", null, null, OpenIntent.Facts, "d");

        // Assert
        Assert.Equal(PathFault.HardLinkRefused, withinDecision.Fault);
        Assert.Equal(PathFault.HardLinkRefused, blockDecision.Fault);
        Assert.True(allowedDecision.IsAllowed);
        Assert.True(followDecision.IsAllowed);
        Assert.True(folderDecision.IsAllowed);
    }

    /// <summary>
    ///     Validates that a file inspected for a conditional deletion is decided as a read: a file with more than one hard
    ///     link is refused in the contained modes unless allowed (and its single link is relied on), and anything that is
    ///     not a regular file is refused as not a regular file.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_DeleteIntent_HardLinkedAndNonFileRefused()
    {
        // Arrange
        using var follow = Open(LinkMode.Follow, PathRules.Posix, "/root");
        using var block = Open(LinkMode.Block, PathRules.Posix, "/root");
        var allowing = new AccessEvaluator(block.Roots, allowHardLinks: true);
        var linked = File1 with { LinkCount = 2 };
        var folder = new EntryFacts(EntryKind.Folder, 1, new FileIdentity(1, 1), FileSystemLocality.Local);
        var pipe = new EntryFacts(EntryKind.Other, 1, new FileIdentity(1, 3), FileSystemLocality.Local);

        // Act
        var hardLinked = block.CheckOpened(linked, "/root/f", null, null, OpenIntent.DeleteFile, "f");
        var allowed = allowing.CheckOpened(linked, "/root/f", null, null, OpenIntent.DeleteFile, "f");
        var followed = follow.CheckOpened(linked, "/root/f", null, null, OpenIntent.DeleteFile, "f");
        var folderDecision = block.CheckOpened(folder, "/root/d", null, null, OpenIntent.DeleteFile, "d");
        var pipeDecision = follow.CheckOpened(pipe, null, null, null, OpenIntent.DeleteFile, "p");
        var single = block.CheckOpened(File1, "/root/f", null, null, OpenIntent.DeleteFile, "f");

        // Assert
        Assert.Equal(PathFault.HardLinkRefused, hardLinked.Fault);
        Assert.True(allowed.IsAllowed);
        Assert.True(followed.IsAllowed);
        Assert.Equal(PathFault.NotRegularFile, folderDecision.Fault);
        Assert.Equal(PathFault.NotRegularFile, pipeDecision.Fault);
        Assert.True(single.IsAllowed);
        Assert.True(block.Evaluator.ReliesOnSingleLink(File1, OpenIntent.DeleteFile));
    }

    /// <summary>
    ///     Validates that an ambiguous real path of a hard-linked file (macOS) makes the check walk-only.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_AmbiguousHardLinkPath_WalkOnly()
    {
        // Arrange: primitives whose hard-link paths are ambiguous, and hard links allowed
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix, HardLinkPathsAmbiguous = true };
        primitives.Existing.Add("/root");
        using var roots = RootSet.Open(primitives, "/root", ["/root"], LinkMode.Within, false);
        var evaluator = new AccessEvaluator(roots, allowHardLinks: true);

        // Act: the reported path names another link of the file, outside the root
        var decision = evaluator.CheckOpened(File1 with { LinkCount = 2 }, "/outside/f", null, null, OpenIntent.ReadFile, "f");

        // Assert: inconclusive, so the walk decides (allowed)
        Assert.True(decision.IsAllowed);
    }

    /// <summary>
    ///     Validates that a folder whose link count is above one (it counts its entries on APFS and its subfolders on
    ///     Linux) still gets the real-path checks where hard-link paths are ambiguous (macOS): a real path outside every
    ///     root is refused with OutsideRoots and, in block mode, a real path not spelled as requested is refused with
    ///     Changed (a rename, not an alias), because folders are never hard-linked on the file systems accepted as local
    ///     (HFS+, which allows folder hard links, is not local).
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_FolderWithSeveralLinks_RealPathChecked()
    {
        // Arrange: primitives whose hard-link paths are ambiguous, a within and a block scope, and a folder with 5 links
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix, HardLinkPathsAmbiguous = true };
        primitives.Existing.Add("/root");
        using var withinRoots = RootSet.Open(primitives, "/root", ["/root"], LinkMode.Within, false);
        using var blockRoots = RootSet.Open(primitives, "/root", ["/root"], LinkMode.Block, false);
        var within = new AccessEvaluator(withinRoots);
        var block = new AccessEvaluator(blockRoots);
        var folder = new EntryFacts(EntryKind.Folder, 5, new FileIdentity(1, 7), FileSystemLocality.Local);

        // Act
        var outside = within.CheckOpened(folder, "/outside/d", withinRoots.Roots[0], ["d"], OpenIntent.ReadFolder, "d");
        var misspelled = block.CheckOpened(folder, "/root/Other", blockRoots.Roots[0], ["d"], OpenIntent.ReadFolder, "d");
        var inside = block.CheckOpened(folder, "/root/d", blockRoots.Roots[0], ["d"], OpenIntent.ReadFolder, "d");

        // Assert
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
        Assert.Equal(PathFault.Changed, misspelled.Fault);
        Assert.True(inside.IsAllowed);
    }

    /// <summary>
    ///     Validates that an opened entry on a file system not known to be local (unknown, such as FUSE, or network) is
    ///     refused with NetworkRefused under a local root in the contained modes, before the hard-link check, and allowed
    ///     when the scope accepted reduced guarantees or in the follow mode.
    /// </summary>
    /// <param name="locality">The name of the entry's file-system locality.</param>
    [Theory]
    [InlineData("Unknown")]
    [InlineData("Network")]
    public void AccessEvaluator_CheckOpened_EntryNotLocal_RefusedUnlessAccepted(string locality)
    {
        // Arrange: a two-link file on that file system, a contained scope, an opted-in scope, and a follow scope
        var facts = File1 with { Locality = Enum.Parse<FileSystemLocality>(locality), LinkCount = 2 };
        using var within = Open(LinkMode.Within, PathRules.Posix, "/root");
        using var follow = Open(LinkMode.Follow, PathRules.Posix, "/root");
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        primitives.Existing.Add("/root");
        using var acceptedRoots = RootSet.Open(primitives, "/root", ["/root"], LinkMode.Within, acceptReducedGuarantees: true);
        var accepted = new AccessEvaluator(acceptedRoots, allowHardLinks: true);

        // Act
        var refused = within.CheckOpened(facts, "/root/mnt/f", within.Roots.Roots[0], ["mnt", "f"], OpenIntent.ReadFile, "mnt/f");
        var allowed = accepted.CheckOpened(facts, "/root/mnt/f", acceptedRoots.Roots[0], ["mnt", "f"], OpenIntent.ReadFile, "mnt/f");

        // Assert
        Assert.Equal(PathFault.NetworkRefused, refused.Fault);
        Assert.True(allowed.IsAllowed);
        Assert.True(follow.CheckOpened(facts, null, null, null, OpenIntent.ReadFile, "f").IsAllowed);
        Assert.True(within.Evaluator.CheckLocality(FileSystemLocality.Local, "f").IsAllowed);
    }

    /// <summary>
    ///     Validates that a listing whose classification reached an entry on another file system than the folder's is
    ///     decided as on a file system not known to be local: refused with NetworkRefused in a contained mode, allowed and
    ///     marked reduced with reduced guarantees accepted, and allowed unmarked in the follow mode; a listing that stayed
    ///     on the folder's file system is allowed unmarked.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckListing_EntryOnOtherFileSystem_RefusedUnlessAccepted()
    {
        // Arrange: an opted-in contained scope, a contained scope without the opt-in, and a follow scope
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        primitives.Existing.Add("/root");
        using var acceptedRoots = RootSet.Open(primitives, "/root", ["/root"], LinkMode.Within, acceptReducedGuarantees: true);
        var accepted = new AccessEvaluator(acceptedRoots);
        using var within = Open(LinkMode.Within, PathRules.Posix, "/root");
        using var follow = Open(LinkMode.Follow, PathRules.Posix, "/root");

        // Act
        var refused = within.Evaluator.CheckListing(crossesFileSystem: true, "d");
        var marked = accepted.CheckListing(crossesFileSystem: true, "d");
        var trusted = follow.Evaluator.CheckListing(crossesFileSystem: true, "d");
        var local = within.Evaluator.CheckListing(crossesFileSystem: false, "d");

        // Assert: an entry on an unclassified file system is never trusted as local
        Assert.Equal(PathFault.NetworkRefused, refused.Fault);
        Assert.True(marked.IsAllowed);
        Assert.True(marked.ReducedGuarantees);
        Assert.True(trusted.IsAllowed);
        Assert.False(trusted.ReducedGuarantees);
        Assert.True(local.IsAllowed);
        Assert.False(local.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that a file system that is not local is allowed under reduced guarantees only with the reduced
    ///     marker, that a local one is never marked, and that the follow mode is never marked.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckLocality_NotLocalAccepted_AllowedAndMarkedReduced()
    {
        // Arrange: an opted-in contained scope, a contained scope without the opt-in, and a follow scope
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        primitives.Existing.Add("/root");
        using var acceptedRoots = RootSet.Open(primitives, "/root", ["/root"], LinkMode.Block, acceptReducedGuarantees: true);
        var accepted = new AccessEvaluator(acceptedRoots);
        using var within = Open(LinkMode.Within, PathRules.Posix, "/root");
        using var follow = Open(LinkMode.Follow, PathRules.Posix, "/root");

        // Act
        var marked = accepted.CheckLocality(FileSystemLocality.Network, "mnt/f");
        var local = accepted.CheckLocality(FileSystemLocality.Local, "f");
        var refused = within.Evaluator.CheckLocality(FileSystemLocality.Unknown, "mnt/f");
        var trusted = follow.Evaluator.CheckLocality(FileSystemLocality.Unknown, "mnt/f");
        var opened = accepted.CheckOpened(
            File1 with { Locality = FileSystemLocality.Unknown }, "/root/mnt/f", acceptedRoots.Roots[0], ["mnt", "f"], OpenIntent.ReadFile, "mnt/f");

        // Assert
        Assert.True(marked.IsAllowed);
        Assert.True(marked.ReducedGuarantees);
        Assert.True(local.IsAllowed);
        Assert.False(local.ReducedGuarantees);
        Assert.Equal(PathFault.NetworkRefused, refused.Fault);
        Assert.False(refused.ReducedGuarantees);
        Assert.True(trusted.IsAllowed);
        Assert.False(trusted.ReducedGuarantees);
        Assert.True(opened.IsAllowed);
        Assert.True(opened.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that an entry that crossed onto another local mount is refused with MountCrossing in both contained
    ///     modes, even when reduced guarantees were accepted, and that an entry that did not cross is allowed.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckMount_CrossedLocal_RefusedEvenWithReducedGuarantees()
    {
        // Arrange: a within scope, a block scope, and a within scope that accepted reduced guarantees
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        primitives.Existing.Add("/root");
        using var within = Open(LinkMode.Within, PathRules.Posix, "/root");
        using var block = Open(LinkMode.Block, PathRules.Posix, "/root");
        using var acceptedRoots = RootSet.Open(primitives, "/root", ["/root"], LinkMode.Within, acceptReducedGuarantees: true);
        var accepted = new AccessEvaluator(acceptedRoots);

        // Act
        var decisions = new[] { within.Evaluator, block.Evaluator, accepted }
            .Select(evaluator => evaluator.CheckMount(crossed: true, FileSystemLocality.Local, "mnt"))
            .ToList();
        var stayed = within.Evaluator.CheckMount(crossed: false, FileSystemLocality.Local, "mnt");

        // Assert
        Assert.All(decisions, decision => Assert.Equal(PathFault.MountCrossing, decision.Fault));
        Assert.All(decisions, decision => Assert.Contains("'mnt'", decision.Message, StringComparison.Ordinal));
        Assert.True(stayed.IsAllowed);
    }

    /// <summary>
    ///     Validates that a crossing onto a file system that is not known to be local is left to the locality decision
    ///     (allowed by the mount rule), so it is refused with NetworkRefused or marked reduced, never MountCrossing.
    /// </summary>
    /// <param name="locality">The name of the crossed file system's locality.</param>
    [Theory]
    [InlineData("Unknown")]
    [InlineData("Network")]
    public void AccessEvaluator_CheckMount_CrossedNotLocal_Allowed(string locality)
    {
        // Arrange
        using var within = Open(LinkMode.Within, PathRules.Posix, "/root");
        var parsed = Enum.Parse<FileSystemLocality>(locality);

        // Act
        var mount = within.Evaluator.CheckMount(crossed: true, parsed, "mnt");
        var byLocality = within.Evaluator.CheckLocality(parsed, "mnt");

        // Assert
        Assert.True(mount.IsAllowed);
        Assert.Equal(PathFault.NetworkRefused, byLocality.Fault);
    }

    /// <summary>
    ///     Validates that the follow mode allows a crossing onto another local mount: it trusts mounts as it trusts
    ///     links.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckMount_FollowMode_Allowed()
    {
        // Arrange
        using var follow = Open(LinkMode.Follow, PathRules.Posix, "/root");

        // Act
        var decision = follow.Evaluator.CheckMount(crossed: true, FileSystemLocality.Local, "mnt");

        // Assert
        Assert.True(decision.IsAllowed);
    }

    /// <summary>
    ///     Validates that a read-only scope refuses every change with Denied in every link mode, and that a writable scope
    ///     allows it.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckChange_ReadOnly_Denied()
    {
        // Arrange
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        primitives.Existing.Add("/root");
        using var follow = RootSet.Open(primitives, "/root", [], LinkMode.Follow, false);
        using var block = RootSet.Open(primitives, "/root", ["/root"], LinkMode.Block, false);

        // Act
        var readOnlyFollow = new AccessEvaluator(follow, readOnly: true).CheckChange("f.txt");
        var readOnlyBlock = new AccessEvaluator(block, readOnly: true).CheckChange("f.txt");
        var writable = new AccessEvaluator(block).CheckChange("f.txt");

        // Assert
        Assert.Equal(PathFault.Denied, readOnlyFollow.Fault);
        Assert.Equal(PathFault.Denied, readOnlyBlock.Fault);
        Assert.Contains("'f.txt'", readOnlyBlock.Message, StringComparison.Ordinal);
        Assert.True(writable.IsAllowed);
    }

    /// <summary>
    ///     Validates that in block mode an entry reached under another spelling than requested is refused: a written
    ///     short-name-shaped name as an alias (ShortName), and the same name read from a listing as a rename (Changed).
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_BlockAlias_RefusedAsShortName()
    {
        // Arrange
        using var block = Open(LinkMode.Block, PathRules.Windows, @"C:\root");
        var root = block.Roots.Roots[0];

        // Act / Assert: a case variant is the same spelling; a written short-shaped name is an alias, unless it was listed
        Assert.True(block.CheckOpened(File1, @"C:\root\LongName.txt", root, ["longName.TXT"], OpenIntent.ReadFile, "x").IsAllowed);
        Assert.Equal(PathFault.ShortName, block.CheckOpened(File1, @"C:\root\LongName.txt", root, ["LONGNA~1.TXT"], OpenIntent.ReadFile, "x").Fault);
        Assert.Equal(
            PathFault.Changed,
            block.CheckOpened(File1, @"C:\root\LongName.txt", root, ["LONGNA~1.TXT"], OpenIntent.ReadFile, "x", requestedFromListing: true).Fault);
    }

    /// <summary>
    ///     Validates that in block mode an entry whose real path spells other names than requested, none of them
    ///     short-name-shaped, is refused with Changed (a rename or exchange, not an alias) under the Windows and POSIX
    ///     rules, also when the number of segments differs, while a case variant stays allowed.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_BlockRenamed_RefusedChanged()
    {
        // Arrange
        using var windows = Open(LinkMode.Block, PathRules.Windows, @"C:\root");
        using var posix = Open(LinkMode.Block, PathRules.Posix, "/root");
        var windowsRoot = windows.Roots.Roots[0];
        var posixRoot = posix.Roots.Roots[0];
        var folder = new EntryFacts(EntryKind.Folder, 2, new FileIdentity(1, 7), FileSystemLocality.Local);
        // Act
        var windowsRenamed = windows.CheckOpened(File1, @"C:\root\LongName.txt", windowsRoot, ["Other.TXT"], OpenIntent.ReadFile, "x");
        var windowsAncestor = windows.CheckOpened(File1, @"C:\root\moved\f.txt", windowsRoot, ["sub", "f.txt"], OpenIntent.ReadFile, "x");
        var windowsDeeper = windows.CheckOpened(File1, @"C:\root\a\b.txt", windowsRoot, ["b.txt"], OpenIntent.ReadFile, "x");
        var windowsShallower = windows.CheckOpened(File1, @"C:\root\b.txt", windowsRoot, ["a", "b.txt"], OpenIntent.ReadFile, "x");
        var windowsCase = windows.CheckOpened(File1, @"C:\root\LongName.txt", windowsRoot, ["longName.TXT"], OpenIntent.ReadFile, "x");
        var posixRenamed = posix.CheckOpened(folder, "/root/Other", posixRoot, ["d"], OpenIntent.ReadFolder, "x");
        var posixCase = posix.CheckOpened(folder, "/root/D", posixRoot, ["d"], OpenIntent.ReadFolder, "x");

        // Assert
        Assert.Equal(PathFault.Changed, windowsRenamed.Fault);
        Assert.Equal(PathFault.Changed, windowsAncestor.Fault);
        Assert.Equal(PathFault.Changed, windowsDeeper.Fault);
        Assert.Equal(PathFault.Changed, windowsShallower.Fault);
        Assert.True(windowsCase.IsAllowed);
        Assert.Equal(PathFault.Changed, posixRenamed.Fault);
        Assert.True(posixCase.IsAllowed);
    }

    /// <summary>
    ///     Validates that a met link is refused in block mode and allowed (to be walked) in within mode.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckLink_BlockRefusesWithinAllows()
    {
        // Arrange
        using var block = Open(LinkMode.Block, PathRules.Posix, "/root");
        using var within = Open(LinkMode.Within, PathRules.Posix, "/root");

        // Act / Assert
        Assert.Equal(PathFault.LinkRefused, block.CheckLink("l").Fault);
        Assert.True(within.CheckLink("l").IsAllowed);
    }

    /// <summary>
    ///     Validates that a link refused in block mode carries the written link path in its decision and names it in the
    ///     message, that a link that is the path itself is described as the link, that an unnamed link keeps the
    ///     unnamed message, and that the within mode allows the link without a link path.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckLink_BlockMode_RefusedWithLinkPath()
    {
        // Arrange
        using var block = Open(LinkMode.Block, PathRules.Posix, "/root");
        using var within = Open(LinkMode.Within, PathRules.Posix, "/root");

        // Act
        var through = block.CheckLink("docs/shared/a.md", "docs/shared");
        var itself = block.CheckLink("docs/shared", "docs/shared");
        var unnamed = block.CheckLink("docs/shared/a.md", null);
        var allowed = within.CheckLink("docs/shared/a.md", "docs/shared");

        // Assert
        Assert.Equal(PathFault.LinkRefused, through.Fault);
        Assert.Equal("docs/shared", through.LinkPath);
        Assert.StartsWith(
            "Path 'docs/shared/a.md' passes through the symbolic link or junction 'docs/shared' that the scope refuses;",
            through.Message,
            StringComparison.Ordinal);
        Assert.StartsWith("Path 'docs/shared' is a symbolic link or junction that the scope refuses;", itself.Message, StringComparison.Ordinal);
        Assert.Null(unnamed.LinkPath);
        Assert.StartsWith("Path 'docs/shared/a.md' passes through a symbolic link or junction that the scope refuses;", unnamed.Message, StringComparison.Ordinal);
        Assert.True(allowed.IsAllowed);
        Assert.Null(allowed.LinkPath);
    }

    /// <summary>
    ///     Validates that a file root allows exactly its own path in the contained modes and refuses a sibling, a longer
    ///     name that starts with its name, its folder, and a path below it; a trailing separator is decided as for a file
    ///     in a folder root.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckWritten_FileRoot_SiblingPrefixParentAndChild_OutsideRoots()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        using var block = OpenOnTree(tree, LinkMode.Block, ["README.md"]);
        using var within = OpenOnTree(tree, LinkMode.Within, ["README.md"]);
        using var folder = OpenOnTree(tree, LinkMode.Block, ["."]);
        var outside = new[] { "other.txt", "README.md.bak", "README.mdx", "README.m", ".", "..", "README.md/child", "README.md/..", "../README.md" };

        // Act / Assert
        foreach (var scope in new[] { block, within })
        {
            Assert.True(Check(scope, "README.md").IsAllowed);
            Assert.True(Check(scope, "./sub/../README.md").IsAllowed);
            Assert.Equal(Check(folder, "README.md/").Fault, Check(scope, "README.md/").Fault);
            Assert.Multiple(outside.Select(form => (Action)(() =>
                Assert.Equal(PathFault.OutsideRoots, Check(scope, form).Fault))).ToArray());
        }
    }

    /// <summary>
    ///     Validates that a hard-linked file at a file root's own name is refused with HardLinkRefused unless hard links
    ///     are allowed, in both contained modes, exactly as in a folder root.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_FileRootHardLinked_RefusedUnlessAllowed()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        using var block = OpenOnTree(tree, LinkMode.Block, ["README.md"]);
        using var within = OpenOnTree(tree, LinkMode.Within, ["README.md"]);

        // Act / Assert
        foreach (var scope in new[] { block, within })
        {
            var root = scope.Roots.Roots[0];
            var linked = File1 with { LinkCount = 3, Identity = root.LeafIdentity!.Value };
            var allowing = new AccessEvaluator(scope.Roots, allowHardLinks: true);
            foreach (var intent in new[] { OpenIntent.ReadFile, OpenIntent.Facts })
            {
                Assert.Equal(PathFault.HardLinkRefused, scope.CheckOpened(linked, root.AllowedPath, root, ["README.md"], intent, "README.md").Fault);
                Assert.True(allowing.CheckOpened(linked, root.AllowedPath, root, ["README.md"], intent, "README.md").IsAllowed);
            }
        }
    }

    /// <summary>
    ///     Validates that an entry opened under a file root is inside the root only if it is the file the root was created
    ///     with, by identity: the same identity is decided as any file is, another identity (a file that replaced it, or a
    ///     different file whose name differs only by case) is refused with OutsideRoots and the hint that names the
    ///     cause, for every intent, in both contained modes; a folder root has no such pin.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_FileRootEntryOfAnotherIdentity_OutsideRoots()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        using var block = OpenOnTree(tree, LinkMode.Block, ["README.md"]);
        using var within = OpenOnTree(tree, LinkMode.Within, ["README.md"]);
        using var folder = OpenOnTree(tree, LinkMode.Within, ["."]);

        // Act / Assert
        foreach (var scope in new[] { block, within })
        {
            var root = scope.Roots.Roots[0];
            var sameIdentity = root.LeafIdentity!.Value;
            var same = File1 with { Identity = sameIdentity };
            var other = File1 with { Identity = new FileIdentity(sameIdentity.Volume + 1, sameIdentity.FileId) };
            foreach (var intent in new[] { OpenIntent.ReadFile, OpenIntent.Facts, OpenIntent.WriteFile, OpenIntent.DeleteFile })
            {
                Assert.True(scope.CheckOpened(same, root.AllowedPath, root, ["README.md"], intent, "README.md").IsAllowed);
                var refused = scope.CheckOpened(other, root.AllowedPath, root, ["README.md"], intent, "README.md");
                Assert.Equal(PathFault.OutsideRoots, refused.Fault);
                Assert.Contains("another file", refused.Hint, StringComparison.Ordinal);
            }

            Assert.True(folder.CheckOpened(other, folder.Roots.Roots[0].AllowedPath + "/README.md", folder.Roots.Roots[0], ["README.md"], OpenIntent.ReadFile, "README.md").IsAllowed);
        }
    }

    /// <summary>
    ///     Validates that a change to a file root is refused with Denied whether or not the scope is read-only, with the
    ///     hint to add a folder root, while a path under a folder root is decided by the read-only option alone, also
    ///     where a folder root contains the file root's file.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckChange_FileRoot_Denied()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Write("sub/x.txt");
        tree.Write("sub/y.txt");
        using var scope = OpenOnTree(tree, LinkMode.Block, ["README.md", "sub", "sub/y.txt"]);
        var rules = scope.Roots.Rules;

        // Act
        var file = scope.Evaluator.CheckChange("README.md", FsPath.Resolve(tree.Root, "README.md", rules));
        var folder = scope.Evaluator.CheckChange("sub/x.txt", FsPath.Resolve(tree.Root, "sub/x.txt", rules));
        var inFolderAndFile = scope.Evaluator.CheckChange("sub/y.txt", FsPath.Resolve(tree.Root, "sub/y.txt", rules));
        var readOnlyFolder = new AccessEvaluator(scope.Roots, readOnly: true).CheckChange("sub/x.txt", FsPath.Resolve(tree.Root, "sub/x.txt", rules));
        var unresolved = scope.Evaluator.CheckChange("README.md", null);

        // Assert
        Assert.Equal(PathFault.Denied, file.Fault);
        Assert.Contains("add a folder root to write", file.Message, StringComparison.Ordinal);
        Assert.True(folder.IsAllowed);
        Assert.True(inFolderAndFile.IsAllowed);
        Assert.Equal(PathFault.Denied, readOnlyFolder.Fault);
        Assert.True(unresolved.IsAllowed);
    }

    /// <summary>
    ///     Validates the decision on the name a write replaces, from the name's metadata: a hard-linked file is refused with
    ///     HardLinkRefused in both contained modes unless hard links are allowed; a link that is at the name now (it
    ///     appeared after the target was reached) is refused as Changed in the contained modes; a new name, a single-link
    ///     file, and a folder (the writer's own refusal) are allowed; and the follow mode makes no such decision.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckWriteName_HardLinkLinkAppearedAndFollow_Decided()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        using var block = OpenOnTree(tree, LinkMode.Block, ["."]);
        using var within = OpenOnTree(tree, LinkMode.Within, ["."]);
        using var follow = new DisposableEvaluator(new AccessEvaluator(RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, [], LinkMode.Follow, false)));
        var single = new ChildMetadata(EntryKind.File, new FileIdentity(1, 2), null, 1);
        var hardLinked = single with { LinkCount = 2 };
        var link = new ChildMetadata(EntryKind.Link, default, null, 1);
        var folder = single with { Kind = EntryKind.Folder };

        // Act / Assert
        foreach (var scope in new[] { block, within })
        {
            var allowing = new AccessEvaluator(scope.Roots, allowHardLinks: true);
            Assert.Equal(PathFault.HardLinkRefused, scope.Evaluator.CheckWriteName(hardLinked, "a.txt").Fault);
            Assert.True(allowing.CheckWriteName(hardLinked, "a.txt").IsAllowed);
            Assert.Equal(PathFault.Changed, scope.Evaluator.CheckWriteName(link, "a.txt").Fault);
            Assert.Equal(PathFault.Changed, allowing.CheckWriteName(link, "a.txt").Fault);
            Assert.True(scope.Evaluator.CheckWriteName(null, "a.txt").IsAllowed);
            Assert.True(scope.Evaluator.CheckWriteName(single, "a.txt").IsAllowed);
            Assert.True(scope.Evaluator.CheckWriteName(folder, "a.txt").IsAllowed);
        }

        Assert.True(follow.Evaluator.CheckWriteName(hardLinked, "a.txt").IsAllowed);
        Assert.True(follow.Evaluator.CheckWriteName(link, "a.txt").IsAllowed);
        Assert.Throws<ArgumentNullException>(() => block.Evaluator.CheckWriteName(single, null!));
    }

    /// <summary>
    ///     Validates the decision of the owner rule that no operation destroys or moves a root (decision C16), from the
    ///     entry's metadata and by identity: the file of a file root is Denied, a folder root and (when asked) a folder
    ///     that holds a root, a nested root or the folder of a file root's file, are NotRegularFile, a folder that holds
    ///     no root, a file, and a free name are allowed, a null input throws, and the follow mode, which has no roots,
    ///     decides nothing.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckRootEntry_RootHolderFileRootLeafAndOthers_DecidedByIdentity()
    {
        // Arrange: a/nested is a folder root, f/leaf.txt a file root; a holds a root, f holds the file root's file
        using var tree = new TestTree();
        tree.Write("a/nested/n.txt");
        tree.Write("f/leaf.txt");
        tree.Write("f/other.txt");
        tree.Write("plain/p.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var baseFolder = primitives.OpenRoot(tree.Root);
        ChildMetadata Read(string relative)
        {
            var parts = relative.Split('/');
            using var folder = parts.Length == 1 ? primitives.OpenRoot(tree.Root) : primitives.OpenRoot(tree.R(string.Join('/', parts[..^1])));
            return primitives.StatChild(folder, parts[^1])!;
        }

        using var contained = OpenOnTree(tree, LinkMode.Within, [tree.R("a/nested"), tree.R("f/leaf.txt")]);
        using var follow = new DisposableEvaluator(new AccessEvaluator(RootSet.Open(primitives, tree.Root, [], LinkMode.Follow, false)));
        var nested = Read("a/nested");
        var holder = Read("a");
        var leaf = Read("f/leaf.txt");
        var leafHolder = Read("f");
        var other = Read("f/other.txt");
        var plain = Read("plain");

        // Act and assert: the file of a file root is Denied however it is asked
        Assert.Equal(PathFault.Denied, contained.Evaluator.CheckRootEntry(leaf, "f/leaf.txt", holdsRoot: false).Fault);
        Assert.Equal(PathFault.Denied, contained.Evaluator.CheckRootEntry(leaf, "f/leaf.txt", holdsRoot: true).Fault);

        // A root is NotRegularFile with or without the holder question, a holder only when asked
        Assert.Equal(PathFault.NotRegularFile, contained.Evaluator.CheckRootEntry(nested, "a/nested", holdsRoot: false).Fault);
        Assert.Equal(PathFault.NotRegularFile, contained.Evaluator.CheckRootEntry(nested, "a/nested", holdsRoot: true).Fault);
        Assert.Equal(PathFault.NotRegularFile, contained.Evaluator.CheckRootEntry(holder, "a", holdsRoot: true).Fault);
        Assert.Equal(PathFault.NotRegularFile, contained.Evaluator.CheckRootEntry(leafHolder, "f", holdsRoot: true).Fault);
        Assert.True(contained.Evaluator.CheckRootEntry(holder, "a", holdsRoot: false).IsAllowed);
        Assert.Contains("never moved, replaced, or deleted", contained.Evaluator.CheckRootEntry(holder, "a", holdsRoot: true).Message, StringComparison.Ordinal);

        // Everything else is allowed: a folder that holds no root, another file, a free name
        Assert.True(contained.Evaluator.CheckRootEntry(plain, "plain", holdsRoot: true).IsAllowed);
        Assert.True(contained.Evaluator.CheckRootEntry(other, "f/other.txt", holdsRoot: true).IsAllowed);
        Assert.True(contained.Evaluator.CheckRootEntry(null, "free", holdsRoot: true).IsAllowed);
        Assert.Throws<ArgumentNullException>(() => contained.Evaluator.CheckRootEntry(plain, null!, holdsRoot: true));

        // The follow mode has no roots: nothing is decided
        Assert.True(follow.Evaluator.CheckRootEntry(leaf, "f/leaf.txt", holdsRoot: true).IsAllowed);
        Assert.True(follow.Evaluator.CheckRootEntry(holder, "a", holdsRoot: true).IsAllowed);
    }

    /// <summary>
    ///     Validates the decision on the name an operation that never follows a link acts on (the owner rules G1 and G2),
    ///     from the name's metadata: a link is refused with LinkRefused naming it (and the hint of the within and follow
    ///     modes) in the block mode and allowed in the within and follow modes; a hard-linked file is refused with
    ///     HardLinkRefused in both contained modes unless hard links are allowed and is never decided in the follow mode;
    ///     a missing name, a single-link file, a folder, and a special file are allowed (the operation's own refusals).
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckNameEntry_LinkHardLinkAndOthers_DecidedPerMode()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        using var block = OpenOnTree(tree, LinkMode.Block, ["."]);
        using var within = OpenOnTree(tree, LinkMode.Within, ["."]);
        using var follow = new DisposableEvaluator(new AccessEvaluator(RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, [], LinkMode.Follow, false)));
        var single = new ChildMetadata(EntryKind.File, new FileIdentity(1, 2), null, 1);
        var hardLinked = single with { LinkCount = 2 };
        var link = new ChildMetadata(EntryKind.Link, default, null, 1);
        var hardLinkedLink = link with { LinkCount = 2 };

        // Act
        var blockLink = block.Evaluator.CheckNameEntry(link, "out/latest");

        // Assert: a link at Block is refused, named by the written path, in every operation that acts on a name
        Assert.Equal(PathFault.LinkRefused, blockLink.Fault);
        Assert.Equal("out/latest", blockLink.LinkPath);
        Assert.Contains("never touches a link", blockLink.Message, StringComparison.Ordinal);
        Assert.Equal(PathFault.LinkRefused, block.Evaluator.CheckNameEntry(hardLinkedLink, "x").Fault);
        Assert.True(within.Evaluator.CheckNameEntry(link, "x").IsAllowed);
        Assert.True(within.Evaluator.CheckNameEntry(hardLinkedLink, "x").IsAllowed);
        Assert.True(follow.Evaluator.CheckNameEntry(link, "x").IsAllowed);

        // Assert: a hard-linked file needs the option in the contained modes and is no decision in the follow mode
        foreach (var scope in new[] { block, within })
        {
            var allowing = new AccessEvaluator(scope.Roots, allowHardLinks: true);
            Assert.Equal(PathFault.HardLinkRefused, scope.Evaluator.CheckNameEntry(hardLinked, "a.txt").Fault);
            Assert.True(allowing.CheckNameEntry(hardLinked, "a.txt").IsAllowed);
            Assert.True(scope.Evaluator.CheckNameEntry(null, "a.txt").IsAllowed);
            Assert.True(scope.Evaluator.CheckNameEntry(single, "a.txt").IsAllowed);
            Assert.True(scope.Evaluator.CheckNameEntry(single with { Kind = EntryKind.Folder, LinkCount = 5 }, "a.txt").IsAllowed);
            Assert.True(scope.Evaluator.CheckNameEntry(hardLinked with { Kind = EntryKind.Other }, "a.txt").IsAllowed);
        }

        Assert.True(follow.Evaluator.CheckNameEntry(hardLinked, "a.txt").IsAllowed);
        Assert.Throws<ArgumentNullException>(() => block.Evaluator.CheckNameEntry(single, null!));
    }

    /// <summary>
    ///     Validates the decision on a link found inside a tree that is being deleted (decision C18): the block mode
    ///     refuses it with LinkRefused, the hint naming the link below the top name and the message saying that the block
    ///     mode never touches a link, with no link path (the link is not a component of the written path); the within and
    ///     follow modes allow it; and only the block mode asks for the scan.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckLinkInTree_BlockRefusedNamingLinkWithinAndFollowAllowed()
    {
        // Arrange
        using var tree = new TestTree();
        using var block = OpenOnTree(tree, LinkMode.Block, ["."]);
        using var within = OpenOnTree(tree, LinkMode.Within, ["."]);
        using var follow = new DisposableEvaluator(new AccessEvaluator(RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, [], LinkMode.Follow, false)));

        // Act
        var refused = block.Evaluator.CheckLinkInTree("work", "a/b/link");

        // Assert
        Assert.Equal(PathFault.LinkRefused, refused.Fault);
        Assert.Null(refused.LinkPath);
        Assert.Equal("work", refused.Input);
        Assert.Contains("'a/b/link'", refused.Message, StringComparison.Ordinal);
        Assert.Contains("never touches a link", refused.Message, StringComparison.Ordinal);
        Assert.True(within.Evaluator.CheckLinkInTree("work", "a/b/link").IsAllowed);
        Assert.True(follow.Evaluator.CheckLinkInTree("work", "a/b/link").IsAllowed);
        Assert.True(block.Evaluator.RefusesLinkInTree);
        Assert.False(within.Evaluator.RefusesLinkInTree);
        Assert.False(follow.Evaluator.RefusesLinkInTree);
        Assert.Throws<ArgumentNullException>(() => block.Evaluator.CheckLinkInTree(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => block.Evaluator.CheckLinkInTree("work", null!));
    }

    /// <summary>
    ///     Validates that the deny patterns decide the real path of an opened entry below its root: the entry, and
    ///     everything below a folder that matches, are denied; a sibling and the root itself are allowed.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_DenyPattern_RealPathBelowRoot_Denied()
    {
        // Arrange
        var folder = new EntryFacts(EntryKind.Folder, 1, new FileIdentity(1, 1), FileSystemLocality.Local);
        using var scope = OpenScripted(new ScriptedPrimitives { Rules = PathRules.Posix }, LinkMode.Within, "/root", ["secrets/**", "**/.git"]);

        // Act
        var entry = scope.CheckOpened(File1, "/root/secrets/key.pem", null, null, OpenIntent.ReadFile, "secrets/key.pem");
        var deep = scope.CheckOpened(File1, "/root/secrets/a/b/c.txt", null, null, OpenIntent.ReadFile, "x");
        var folderItself = scope.CheckOpened(folder, "/root/secrets", null, null, OpenIntent.ReadFolder, "secrets");
        var nameAnchored = scope.CheckOpened(File1, "/root/a/b/.git/config", null, null, OpenIntent.ReadFile, "x");
        var sibling = scope.CheckOpened(File1, "/root/pub/key.pem", null, null, OpenIntent.ReadFile, "pub/key.pem");
        var root = scope.CheckOpened(folder, "/root", null, null, OpenIntent.ReadFolder, ".");

        // Assert
        Assert.All(
            new[] { entry, deep, folderItself, nameAnchored },
            decision =>
            {
                Assert.Equal(PathFault.Denied, decision.Fault);
                Assert.False(decision.IsAllowed);
            });
        Assert.True(sibling.IsAllowed);
        Assert.True(root.IsAllowed);
    }

    /// <summary>
    ///     Validates that case cannot avoid a pattern: a real path that differs from the pattern only by case, as a
    ///     case-insensitive Linux or macOS volume reports the spelling looked up, and a decomposed Unicode spelling are
    ///     denied.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_CaseVariantRealPath_Denied()
    {
        // Arrange
        using var scope = OpenScripted(new ScriptedPrimitives { Rules = PathRules.Posix }, LinkMode.Within, "/root", ["secrets/**", "caf\u00e9/**"]);

        // Act / Assert
        foreach (var real in new[] { "/root/SECRETS/Key.PEM", "/root/Secrets", "/root/sEcReTs/a/b", "/root/cafe\u0301/x", "/root/CAF\u00c9/x" })
        {
            Assert.Equal(PathFault.Denied, scope.CheckOpened(File1, real, null, null, OpenIntent.ReadFile, "x").Fault);
        }

        Assert.True(scope.CheckOpened(File1, "/root/secret/key", null, null, OpenIntent.ReadFile, "x").IsAllowed);
    }

    /// <summary>
    ///     Validates the place of the deny step: after the real path is known to be under a root and before the hard-link
    ///     refusal and the block-mode spelling check, so a denied entry that is also hard-linked or renamed is Denied, not
    ///     HardLinkRefused or Changed, and an entry outside every root is still OutsideRoots.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_DenyBeforeHardLinkAndSpelling_DeniedFirst()
    {
        // Arrange: the same evaluators with and without the pattern
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        using var denying = OpenScripted(primitives, LinkMode.Block, "/root", ["secrets/**"]);
        using var plain = OpenScripted(primitives, LinkMode.Block, "/root", []);
        var linked = File1 with { LinkCount = 2 };

        // Act
        var hardLinkedPlain = plain.CheckOpened(linked, "/root/secrets/f", null, null, OpenIntent.ReadFile, "f");
        var hardLinkedDenied = denying.CheckOpened(linked, "/root/secrets/f", null, null, OpenIntent.ReadFile, "f");
        var renamedPlain = plain.CheckOpened(File1, "/root/secrets/f", plain.Roots.Roots[0], ["pub", "f"], OpenIntent.ReadFile, "pub/f");
        var renamedDenied = denying.CheckOpened(File1, "/root/secrets/f", denying.Roots.Roots[0], ["pub", "f"], OpenIntent.ReadFile, "pub/f");
        var outside = denying.CheckOpened(File1, "/elsewhere/secrets/f", null, null, OpenIntent.ReadFile, "f");

        // Assert
        Assert.Equal(PathFault.HardLinkRefused, hardLinkedPlain.Fault);
        Assert.Equal(PathFault.Denied, hardLinkedDenied.Fault);
        Assert.Equal(PathFault.Changed, renamedPlain.Fault);
        Assert.Equal(PathFault.Denied, renamedDenied.Fault);
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
    }

    /// <summary>
    ///     Validates that the pattern is anchored to the deepest root that contains the real path: with a nested root, the
    ///     outer-anchored spelling does not match below the inner root and the inner-anchored one does.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_NestedRoot_AnchoredToDeepestRoot()
    {
        // Arrange: root and root/docs are both roots
        using var tree = new TestTree();
        tree.Write("docs/secrets/key.txt");
        using var outer = OpenDenying(tree, LinkMode.Within, [".", "docs"], ["docs/secrets/**"]);
        using var inner = OpenDenying(tree, LinkMode.Within, [".", "docs"], ["secrets/**"]);
        var real = tree.R("docs/secrets/key.txt");

        // Act
        var outerAnchored = outer.CheckOpened(File1, real, null, null, OpenIntent.ReadFile, "x");
        var innerAnchored = inner.CheckOpened(File1, real, null, null, OpenIntent.ReadFile, "x");
        var outerFile = outer.CheckOpened(File1, tree.R("docs/secrets/key.txt"), null, null, OpenIntent.ReadFile, "x");

        // Assert
        Assert.True(outerAnchored.IsAllowed);
        Assert.Equal(PathFault.Denied, innerAnchored.Fault);
        Assert.True(outerFile.IsAllowed);
    }

    /// <summary>
    ///     Validates that the key of an entry reached through a file root is its leaf name, which a pattern can deny.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_FileRoot_LeafNameDenied()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        using var denying = OpenDenying(tree, LinkMode.Within, ["README.md"], ["readme.md"]);
        using var other = OpenDenying(tree, LinkMode.Within, ["README.md"], ["license.*"]);
        var leaf = denying.Roots.Roots[0];
        var facts = new EntryFacts(EntryKind.File, 1, leaf.LeafIdentity!.Value, FileSystemLocality.Local);

        // Act
        var denied = denying.CheckOpened(facts, tree.R("README.md"), leaf, ["README.md"], OpenIntent.ReadFile, "README.md");
        var allowed = other.CheckOpened(facts, tree.R("README.md"), other.Roots.Roots[0], ["README.md"], OpenIntent.ReadFile, "README.md");

        // Assert
        Assert.Equal(PathFault.Denied, denied.Fault);
        Assert.True(allowed.IsAllowed);
    }

    /// <summary>
    ///     Validates that, where the real path of a hard-linked file may name another link (macOS), the deny rules cannot
    ///     be decided and a hard-linked file is denied (fail closed), while without deny patterns the walk alone decides.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_AmbiguousHardLinkPathWithDenyPatterns_FailsClosed()
    {
        // Arrange: hard links are allowed, so only the deny rules could refuse the file
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix, HardLinkPathsAmbiguous = true };
        using var denying = OpenScripted(primitives, LinkMode.Within, "/root", ["secrets/**"], allowHardLinks: true);
        using var plain = OpenScripted(primitives, LinkMode.Within, "/root", [], allowHardLinks: true);
        var linked = File1 with { LinkCount = 2 };

        // Act
        var denied = denying.CheckOpened(linked, "/outside/f", null, null, OpenIntent.ReadFile, "f");
        var walkOnly = plain.CheckOpened(linked, "/outside/f", null, null, OpenIntent.ReadFile, "f");
        var single = denying.CheckOpened(File1, "/root/pub/f", null, null, OpenIntent.ReadFile, "f");

        // Assert
        Assert.Equal(PathFault.Denied, denied.Fault);
        Assert.True(walkOnly.IsAllowed);
        Assert.True(single.IsAllowed);
    }

    /// <summary>
    ///     Validates the alias rule for a real path read from a handle on a file system that is not local (a scope accepts
    ///     one only with reduced guarantees), where the path may be echoed as looked up: a segment shaped like a short
    ///     (8.3) alias is refused with ShortName, on any operating system; the same name on a local file system is an
    ///     ordinary name, and under Windows rules, whose handles report the long name, no segment is judged by its shape.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_AliasShapeOnNonLocalFileSystem_ShortName()
    {
        // Arrange
        var network = File1 with { Locality = FileSystemLocality.Network };
        using var posix = OpenScripted(new ScriptedPrimitives { Rules = PathRules.Posix }, LinkMode.Within, "/root", ["secrets/**"], acceptReduced: true);
        using var windows = OpenScripted(new ScriptedPrimitives { Rules = PathRules.Windows }, LinkMode.Within, @"C:\root", ["secrets/**"], acceptReduced: true);

        // Act
        var alias = posix.CheckOpened(network, "/root/SECRET~1/f.txt", null, null, OpenIntent.ReadFile, "x");
        var ordinary = posix.CheckOpened(network, "/root/pub/f.txt", null, null, OpenIntent.ReadFile, "x");
        var local = posix.CheckOpened(File1, "/root/SECRET~1/f.txt", null, null, OpenIntent.ReadFile, "x");
        var denied = posix.CheckOpened(network, "/root/secrets/f.txt", null, null, OpenIntent.ReadFile, "x");
        var windowsHandle = windows.CheckOpened(network, @"C:\root\SECRET~1\f.txt", null, null, OpenIntent.ReadFile, "x");

        // Assert
        Assert.Equal(PathFault.ShortName, alias.Fault);
        Assert.True(ordinary.IsAllowed);
        Assert.True(local.IsAllowed);
        Assert.Equal(PathFault.Denied, denied.Fault);
        Assert.True(windowsHandle.IsAllowed);
    }

    /// <summary>
    ///     Validates that a scope without deny patterns decides an opened entry exactly as before: the same real paths
    ///     the patterns refuse are allowed, and the evaluator reports no deny rules.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckOpened_NoPatterns_IdenticalToToday()
    {
        // Arrange
        using var scope = OpenScripted(new ScriptedPrimitives { Rules = PathRules.Posix }, LinkMode.Within, "/root", []);

        // Act / Assert
        Assert.False(scope.Evaluator.HasDenyRules);
        Assert.True(scope.Evaluator.Deny.IsEmpty);
        Assert.True(scope.CheckOpened(File1, "/root/secrets/key.pem", null, null, OpenIntent.ReadFile, "x").IsAllowed);
        Assert.True(scope.CheckOpened(File1, "/root/SECRET~1/key.pem", null, null, OpenIntent.ReadFile, "x").IsAllowed);
        Assert.Empty(scope.Evaluator.DeniedListedNames("/root", [new DirectoryEntry("secrets", EntryKind.Folder)]));
    }

    /// <summary>
    ///     Validates the decision on the names an operation will use below a held folder: the real path of the folder plus
    ///     the names is matched, a name is denied whether or not it exists, a chain of names is decided together, and a
    ///     scope without deny patterns decides nothing.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckDeniedName_NewNameAndChain_DecidedOnRealPathOfFolder()
    {
        // Arrange: root/docs exists; docs/secrets does not
        using var tree = new TestTree();
        tree.Folder("docs");
        using var denying = OpenDenying(tree, LinkMode.Within, ["."], ["docs/secrets/**", "**/*.pem"]);
        using var plain = OpenDenying(tree, LinkMode.Within, ["."], []);
        using var docs = denying.Roots.Primitives.OpenRoot(tree.R("docs"));

        // Act
        var missingDenied = denying.Evaluator.CheckDeniedName(docs, ["secrets"], "docs/secrets");
        var chain = denying.Evaluator.CheckDeniedName(docs, ["secrets", "new", "f.txt"], "docs/secrets/new/f.txt");
        var byName = denying.Evaluator.CheckDeniedName(docs, ["key.PEM"], "docs/key.PEM");
        var allowed = denying.Evaluator.CheckDeniedName(docs, ["fresh", "f.txt"], "docs/fresh/f.txt");
        var noPatterns = plain.Evaluator.CheckDeniedName(docs, ["secrets"], "docs/secrets");

        // Assert
        Assert.Equal(PathFault.Denied, missingDenied.Fault);
        Assert.Equal(PathFault.Denied, chain.Fault);
        Assert.Equal(PathFault.Denied, byName.Fault);
        Assert.True(allowed.IsAllowed);
        Assert.True(noPatterns.IsAllowed);
        Assert.Throws<ArgumentNullException>(() => denying.Evaluator.CheckDeniedName(null!, ["a"], "a"));
    }

    /// <summary>
    ///     Validates the alias rule for a name that is text: under Windows rules, and on a file system that is not local,
    ///     a name shaped like a short (8.3) alias is refused with ShortName, because it could name a denied entry and is
    ///     never resolved to a real path; on a local POSIX file system it is an ordinary name.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckDeniedName_AliasShapedText_ShortNameUnderWindowsRulesAndNonLocal()
    {
        // Arrange
        var windowsPrimitives = new ScriptedPrimitives { Rules = PathRules.Windows };
        var posixPrimitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        var nonLocalPrimitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        nonLocalPrimitives.Facts["/root/docs"] = File1 with { Kind = EntryKind.Folder, Locality = FileSystemLocality.Network };
        using var windows = OpenScripted(windowsPrimitives, LinkMode.Within, @"C:\root", ["**/*.pem"]);
        using var posix = OpenScripted(posixPrimitives, LinkMode.Within, "/root", ["**/*.pem"]);
        using var nonLocal = OpenScripted(nonLocalPrimitives, LinkMode.Within, "/root", ["**/*.pem"], acceptReduced: true);
        windowsPrimitives.Existing.Add(@"C:\root\docs");
        posixPrimitives.Existing.Add("/root/docs");
        nonLocalPrimitives.Existing.Add("/root/docs");
        using var windowsDocs = windows.Roots.Primitives.OpenRoot(@"C:\root\docs");
        using var posixDocs = posix.Roots.Primitives.OpenRoot("/root/docs");
        using var nonLocalDocs = nonLocal.Roots.Primitives.OpenRoot("/root/docs");

        // Act
        var onWindows = windows.Evaluator.CheckDeniedName(windowsDocs, ["LONGKE~1.TXT"], "x");
        var onPosix = posix.Evaluator.CheckDeniedName(posixDocs, ["LONGKE~1.TXT"], "x");
        var onNonLocal = nonLocal.Evaluator.CheckDeniedName(nonLocalDocs, ["LONGKE~1.TXT"], "x");
        var ordinaryOnNonLocal = nonLocal.Evaluator.CheckDeniedName(nonLocalDocs, ["plain.txt"], "x");

        // Assert
        Assert.Equal(PathFault.ShortName, onWindows.Fault);
        Assert.True(onPosix.IsAllowed);
        Assert.Equal(PathFault.ShortName, onNonLocal.Fault);
        Assert.True(ordinaryOnNonLocal.IsAllowed);
    }

    /// <summary>
    ///     Validates the alias rule on a FAT file system under POSIX rules (issue 38): a FAT volume (vfat or msdos on
    ///     Linux, msdos on macOS) finds an entry by its short alias as well as by its long name, and is classified by the
    ///     primitives' own type detection, never as local, so a name shaped like an alias is refused with ShortName where
    ///     deny patterns are set, while the same name on a local ext4 or APFS volume is an ordinary name. The decision
    ///     comes from the detected type, never from the text of the path.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckDeniedName_FatFileSystemUnderPosixRules_AliasShapedNameShortName()
    {
        // Arrange: the localities that the Linux and macOS classifiers report for the FAT family and for local volumes
        var vfat = LinuxPrimitives.ClassifyFileSystemType(0x4D44UL);
        var msdos = MacPrimitives.ClassifyFileSystem("msdos", 0x00001000, 0);
        var ext4 = LinuxPrimitives.ClassifyFileSystemType(0xEF53UL);
        var apfs = MacPrimitives.ClassifyFileSystem("apfs", 0x00001000, 0);
        Assert.Equal(FileSystemLocality.Local, ext4);
        Assert.Equal(FileSystemLocality.Local, apfs);
        Assert.NotEqual(FileSystemLocality.Local, vfat);
        Assert.NotEqual(FileSystemLocality.Local, msdos);
        var outcomes = new List<string>();

        foreach (var locality in new[] { vfat, msdos, ext4, apfs })
        {
            var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
            primitives.Facts["/root/docs"] = File1 with { Kind = EntryKind.Folder, Locality = locality };
            using var scope = OpenScripted(primitives, LinkMode.Within, "/root", ["docs/LongFileName.txt"], acceptReduced: true);
            primitives.Existing.Add("/root/docs");
            using var docs = scope.Roots.Primitives.OpenRoot("/root/docs");

            // Act
            var alias = scope.Evaluator.CheckDeniedName(docs, ["LONGFI~1.TXT"], "docs/LONGFI~1.TXT");
            var longName = scope.Evaluator.CheckDeniedName(docs, ["LongFileName.txt"], "docs/LongFileName.txt");
            outcomes.Add($"{alias.Fault}/{longName.Fault}");
        }

        // Assert: the alias is refused on FAT (its long name is denied by the pattern), and is an ordinary name elsewhere
        Assert.Equal(["ShortName/Denied", "ShortName/Denied", "None/Denied", "None/Denied"], outcomes);
    }

    /// <summary>Names with a code point that has no normalized form, built in code (an attribute cannot hold an unpaired surrogate).</summary>
    public static readonly TheoryData<string> InvalidNames = ["a\uD800b", "a\uDC00b", "a\uFFFEb"];

    /// <summary>
    ///     Validates that a name with a code point that has no normalized form (a lone surrogate or U+FFFE, which NTFS
    ///     can store) is refused with Denied and the unnormalizable hint where deny patterns are set, whether it is the
    ///     final name, one of a chain, or a listed name, and never throws; a scope without patterns decides nothing
    ///     (issue 44).
    /// </summary>
    /// <param name="name">A name with an invalid code point.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void AccessEvaluator_CheckDeniedName_InvalidCodePointInName_DeniedFailClosed(string name)
    {
        // Arrange
        var primitives = new ScriptedPrimitives { Rules = PathRules.Posix };
        using var denying = OpenScripted(primitives, LinkMode.Within, "/root", ["**/*.pem"]);
        using var plain = OpenScripted(new ScriptedPrimitives { Rules = PathRules.Posix }, LinkMode.Within, "/root", []);
        primitives.Existing.Add("/root/docs");
        using var docs = denying.Roots.Primitives.OpenRoot("/root/docs");
        DirectoryEntry[] entries = [new(name, EntryKind.File), new("ok.txt", EntryKind.File)];

        // Act
        var final = denying.Evaluator.CheckDeniedName(docs, [name], "docs/x");
        var chain = denying.Evaluator.CheckDeniedName(docs, ["ok", name, "f.txt"], "docs/ok/x/f.txt");
        var ordinary = denying.Evaluator.CheckDeniedName(docs, ["ok.txt"], "docs/ok.txt");
        var listed = denying.Evaluator.DeniedListedNames("/root/docs", entries);
        var realPath = denying.Evaluator.DeniedListedNames("/root/" + name, entries);

        // Assert
        Assert.Equal(PathFault.Denied, final.Fault);
        Assert.Equal(DenyRules.UnnormalizableHint, final.Hint);
        Assert.Equal(PathFault.Denied, chain.Fault);
        Assert.Equal(DenyRules.UnnormalizableHint, chain.Hint);
        Assert.True(ordinary.IsAllowed);
        Assert.Equal([(name, DenyRules.UnnormalizableHint)], listed.Select(d => (d.Name, d.Hint)));
        Assert.Equal(
            [(name, DenyRules.UnnormalizableHint), ("ok.txt", DenyRules.UnnormalizableHint)],
            realPath.Select(d => (d.Name, d.Hint)));
        Assert.Empty(plain.Evaluator.DeniedListedNames("/root/docs", entries));
    }

    /// <summary>
    ///     Validates that the real path of an opened entry with a segment that has no normalized form is refused with
    ///     Denied and the unnormalizable hint, not the unprovable one (issue 44), while a real path that cannot be told
    ///     keeps the unprovable hint and an ordinary real path is allowed.
    /// </summary>
    /// <param name="name">A name with an invalid code point.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void AccessEvaluator_CheckOpened_InvalidCodePointInRealPath_DeniedUnnormalizableHint(string name)
    {
        // Arrange
        using var scope = OpenScripted(new ScriptedPrimitives { Rules = PathRules.Posix }, LinkMode.Within, "/root", ["**/*.pem"]);

        // Act
        var invalid = scope.CheckOpened(File1, "/root/docs/" + name, null, null, OpenIntent.ReadFile, "x");
        var ordinary = scope.CheckOpened(File1, "/root/docs/ok.txt", null, null, OpenIntent.ReadFile, "x");

        // Assert
        Assert.Equal(PathFault.Denied, invalid.Fault);
        Assert.Equal(DenyRules.UnnormalizableHint, invalid.Hint);
        Assert.True(ordinary.IsAllowed);
    }

    /// <summary>
    ///     Validates that listed names are decided on the folder's real path plus the name (no alias test, because a listed
    ///     name is the stored one), and that an unknown real path fails closed with every name denied.
    /// </summary>
    [Fact]
    public void AccessEvaluator_DeniedListedNames_RealPathPlusName_UnknownPathFailsClosed()
    {
        // Arrange
        using var scope = OpenScripted(new ScriptedPrimitives { Rules = PathRules.Posix }, LinkMode.Within, "/root", ["docs/secrets/**", "**/*.pem"]);
        DirectoryEntry[] entries = [new("Secrets", EntryKind.Folder), new("a.PEM", EntryKind.File), new("SECRET~1", EntryKind.Folder), new("ok.txt", EntryKind.File)];

        // Act
        var inDocs = scope.Evaluator.DeniedListedNames("/root/docs", entries);
        var inRoot = scope.Evaluator.DeniedListedNames("/root", entries);
        var unknown = scope.Evaluator.DeniedListedNames(null, entries);
        var outside = scope.Evaluator.DeniedListedNames("/elsewhere", entries);

        // Assert
        Assert.Equal(["Secrets", "a.PEM"], inDocs.Select(d => d.Name));
        Assert.All(inDocs, d => Assert.Equal(DenyRules.DeniedHint, d.Hint));
        Assert.Equal(["a.PEM"], inRoot.Select(d => d.Name));
        Assert.Equal(["Secrets", "a.PEM", "SECRET~1", "ok.txt"], unknown.Select(d => d.Name));
        Assert.Equal(["Secrets", "a.PEM", "SECRET~1", "ok.txt"], outside.Select(d => d.Name));
        Assert.All([.. unknown, .. outside], d => Assert.Equal(DenyRules.UnprovableHint, d.Hint));
    }

    /// <summary>
    ///     Validates the decision where a folder is created, immediately before it is created: the real path of the held
    ///     folder is read again, a denied name is refused with Denied, a name that is not denied and a scope without
    ///     patterns are allowed, and a null argument is refused.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckFolderCreation_DeniedName_RefusedBeforeCreate()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Folder("docs");
        using var denying = OpenDenying(tree, LinkMode.Block, ["."], ["docs/secrets/**"]);
        using var plain = OpenDenying(tree, LinkMode.Block, ["."], []);
        using var docs = denying.Roots.Primitives.OpenRoot(tree.R("docs"));

        // Act
        var denied = denying.Evaluator.CheckFolderCreation(docs, "Secrets", "docs/Secrets");
        var allowed = denying.Evaluator.CheckFolderCreation(docs, "new", "docs/new");
        var noPatterns = plain.Evaluator.CheckFolderCreation(docs, "secrets", "docs/secrets");

        // Assert
        Assert.Equal(PathFault.Denied, denied.Fault);
        Assert.True(allowed.IsAllowed);
        Assert.True(noPatterns.IsAllowed);
        Assert.Throws<ArgumentNullException>(() => denying.Evaluator.CheckFolderCreation(null!, "a", "a"));
        Assert.Throws<ArgumentNullException>(() => denying.Evaluator.CheckFolderCreation(docs, null!, "a"));
        Assert.Throws<ArgumentNullException>(() => denying.Evaluator.CheckFolderCreation(docs, "a", null!));
    }

    /// <summary>
    ///     Validates that a subtree scan of a tree deletion refuses a folder that holds a denied entry at any depth, allows
    ///     one that holds none (and one that no pattern could match below, which is never listed), and returns the folder's
    ///     key.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckSubtree_HoldsDeniedEntry_RefusedWithKey()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("deep/a/b/.git/HEAD");
        tree.Write("clean/a/b/f.txt");
        tree.Write("docs/pub.md");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var denying = OpenDenying(tree, LinkMode.Within, ["."], ["**/.git", "docs/secrets/**"], primitives);
        using var plain = OpenDenying(tree, LinkMode.Within, ["."], []);
        using var rootFolder = denying.Roots.Primitives.OpenRoot(tree.Root);

        // Act
        var (deep, deepKey) = denying.Evaluator.CheckSubtree(rootFolder, "deep", "deep");
        var (clean, cleanKey) = denying.Evaluator.CheckSubtree(rootFolder, "clean", "clean");
        var (docs, docsKey) = denying.Evaluator.CheckSubtree(rootFolder, "docs", "docs");
        var (none, noneKey) = plain.Evaluator.CheckSubtree(rootFolder, "deep", "deep");

        // Assert
        Assert.Equal(PathFault.Denied, deep.Fault);
        Assert.Equal(["deep"], deepKey);
        Assert.True(clean.IsAllowed);
        Assert.Equal(["clean"], cleanKey);
        Assert.True(docs.IsAllowed);
        Assert.Equal(["docs"], docsKey);
        Assert.True(none.IsAllowed);
        Assert.Empty(noneKey);
    }

    /// <summary>
    ///     Validates the decision on the source end of a move: a denied source name is never moved out (moving is how a
    ///     denied entry would be un-denied), and the destination end as it will be after the move, including folders that
    ///     do not exist yet, is denied when a pattern matches it or a folder above it.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckMoveEnds_SourceAndDestinationEnds_Denied()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/secrets/key.txt");
        tree.Write("docs/public.md");
        using var scope = OpenDenying(tree, LinkMode.Within, ["."], ["docs/secrets/**"]);
        using var docs = scope.Roots.Primitives.OpenRoot(tree.R("docs"));
        using var secrets = scope.Roots.Primitives.OpenRoot(tree.R("docs/secrets"));

        // Act
        var sourceDenied = scope.Evaluator.CheckMoveEnds(Ends("docs/secrets/key.txt", secrets, "key.txt", EntryKind.File, "docs/k.txt", docs, "k.txt"));
        var destinationDenied = scope.Evaluator.CheckMoveEnds(Ends("docs/public.md", docs, "public.md", EntryKind.File, "docs/secrets/p.md", docs, "secrets", "p.md"));
        var newChainDenied = scope.Evaluator.CheckMoveEnds(Ends("docs/public.md", docs, "public.md", EntryKind.File, "docs/secrets/a/b/p.md", docs, "SECRETS", "a", "b", "p.md"));
        var allowed = scope.Evaluator.CheckMoveEnds(Ends("docs/public.md", docs, "public.md", EntryKind.File, "docs/new/p.md", docs, "new", "p.md"));

        // Assert
        Assert.Equal(PathFault.Denied, sourceDenied.Fault);
        Assert.Equal(PathFault.Denied, destinationDenied.Fault);
        Assert.Equal(PathFault.Denied, newChainDenied.Fault);
        Assert.True(allowed.IsAllowed);
    }

    /// <summary>
    ///     Validates the anchor shift of a folder move: a root-anchored pattern stops matching when an ancestor moves
    ///     ('docs' to 'pub' would un-deny docs/secrets) and starts matching when a folder is moved under a name ('tmp/vault'
    ///     to 'vault'), so both are refused when the subtree holds an entry the pattern matches at either place, while a
    ///     name-anchored pattern survives a move and a folder that no pattern could match below is not even listed.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckMoveEnds_FolderAnchorShift_RefusedWhenSubtreeHoldsDenied()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/secrets/key.txt");
        tree.Write("tmp/vault/secrets/x.txt");
        tree.Write("lib/inner/.git/HEAD");
        tree.Write("lib/plain/p.txt");
        tree.Write("other/o.txt");
        tree.Folder("tmp/cache");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var anchoredPrimitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = OpenDenying(tree, LinkMode.Within, ["."], ["docs/secrets/**", "vault/secrets/**", "**/.git"], primitives);
        using var anchoredOnly = OpenDenying(tree, LinkMode.Within, ["."], ["docs/secrets/**"], anchoredPrimitives);
        using var rootFolder = scope.Roots.Primitives.OpenRoot(tree.Root);
        using var tmp = scope.Roots.Primitives.OpenRoot(tree.R("tmp"));
        using var lib = scope.Roots.Primitives.OpenRoot(tree.R("lib"));

        // Act
        var away = scope.Evaluator.CheckMoveEnds(Ends("docs", rootFolder, "docs", EntryKind.Folder, "pub", rootFolder, "pub"));
        var under = scope.Evaluator.CheckMoveEnds(Ends("tmp/vault", tmp, "vault", EntryKind.Folder, "vault", rootFolder, "vault"));
        var holdsName = scope.Evaluator.CheckMoveEnds(Ends("lib/inner", lib, "inner", EntryKind.Folder, "inner", rootFolder, "inner"));
        var plain = scope.Evaluator.CheckMoveEnds(Ends("lib/plain", lib, "plain", EntryKind.Folder, "plain2", rootFolder, "plain2"));
        var file = scope.Evaluator.CheckMoveEnds(Ends("tmp/cache", tmp, "cache", EntryKind.File, "cache2", rootFolder, "cache2"));
        var free = anchoredOnly.Evaluator.CheckMoveEnds(Ends("other", rootFolder, "other", EntryKind.Folder, "other2", rootFolder, "other2"));

        // Assert
        Assert.Equal(PathFault.Denied, away.Fault);
        Assert.Equal(PathFault.Denied, under.Fault);
        Assert.Equal(PathFault.Denied, holdsName.Fault);
        Assert.True(plain.IsAllowed);
        Assert.True(file.IsAllowed);
        Assert.True(free.IsAllowed);
        Assert.DoesNotContain(tree.R("other"), anchoredPrimitives.ListedRealPaths);
        Assert.Empty(anchoredPrimitives.ListedRealPaths);
    }

    /// <summary>
    ///     Validates that a subtree that cannot be proved free of denied names is refused (fail closed): a folder below
    ///     the source that is on another mount.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckMoveEnds_SubtreeCannotBeScanned_Denied()
    {
        // Arrange: pub is reported on another mount than the root; a listing that nests without end exceeds the bound
        Assert.SkipWhen((FileSystemPrimitives.ForCurrentPlatform().Capabilities & PrimitiveCapabilities.HandleMount) == 0, "the platform reports no mounts");
        using var tree = new TestTree();
        tree.Write("src/inner/f.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("src/inner")),
        };
        using var scope = OpenDenying(tree, LinkMode.Within, ["."], ["**/.git"], primitives);
        using var rootFolder = scope.Roots.Primitives.OpenRoot(tree.Root);

        // Act
        var otherMount = scope.Evaluator.CheckMoveEnds(Ends("src", rootFolder, "src", EntryKind.Folder, "src2", rootFolder, "src2"));

        // Assert
        Assert.Equal(PathFault.Denied, otherMount.Fault);
        Assert.Contains("cannot be proved", otherMount.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates that a scope without deny patterns allows every pair of ends in every link mode (with and without an
    ///     existing destination, overwriting or not), carries the ends it was given, and refuses a null.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckMoveEnds_NoPatterns_AllowsEveryPairOfEnds()
    {
        // Arrange
        using var tree = new TestTree();
        using var block = OpenOnTree(tree, LinkMode.Block, ["."]);
        using var follow = new DisposableEvaluator(new AccessEvaluator(RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, [], LinkMode.Follow, false)));
        using var rootFolder = block.Roots.Primitives.OpenRoot(tree.Root);
        var file = new ChildMetadata(EntryKind.File, new FileIdentity(1, 1), null, 1);
        var link = new ChildMetadata(EntryKind.Link, new FileIdentity(1, 2), null, 1);
        var free = new MoveEnds("a.txt", "b.txt", null, ["a.txt"], file, null, ["b.txt"], null, false, rootFolder, "a.txt", rootFolder, ["b.txt"]);
        var replacing = new MoveEnds("a.txt", "b.txt", null, ["a.txt"], link, null, ["b.txt"], file, true, rootFolder, "a.txt", rootFolder, ["b.txt"]);

        // Act / Assert
        Assert.True(block.Evaluator.CheckMoveEnds(free).IsAllowed);
        Assert.True(block.Evaluator.CheckMoveEnds(replacing).IsAllowed);
        Assert.True(follow.Evaluator.CheckMoveEnds(free).IsAllowed);
        Assert.True(follow.Evaluator.CheckMoveEnds(replacing).IsAllowed);
        Assert.Throws<ArgumentNullException>(() => block.Evaluator.CheckMoveEnds(null!));
    }

    /// <summary>
    ///     Validates the change decision for a target whose root is known (a target reached through a link): a file root
    ///     is refused with Denied and the hint to add a folder root, a folder root and the follow mode (no root) are
    ///     allowed, and a read-only scope refuses every root.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckChangeUnder_FileRootFolderRootAndReadOnly_Decided()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Write("sub/x.txt");
        using var scope = OpenOnTree(tree, LinkMode.Within, ["README.md", "sub"]);
        var fileRoot = scope.Roots.Roots.Single(root => root.IsFile);
        var folderRoot = scope.Roots.Roots.Single(root => !root.IsFile);
        var readOnly = new AccessEvaluator(scope.Roots, readOnly: true);

        // Act
        var file = scope.Evaluator.CheckChangeUnder("link", fileRoot);
        var folder = scope.Evaluator.CheckChangeUnder("link", folderRoot);
        var noRoot = scope.Evaluator.CheckChangeUnder("link", null);

        // Assert
        Assert.Equal(PathFault.Denied, file.Fault);
        Assert.Contains("add a folder root to write", file.Message, StringComparison.Ordinal);
        Assert.True(folder.IsAllowed);
        Assert.True(noRoot.IsAllowed);
        Assert.Equal(PathFault.Denied, readOnly.CheckChangeUnder("link", folderRoot).Fault);
        Assert.Equal(PathFault.Denied, readOnly.CheckChangeUnder("link", null).Fault);
    }

    /// <summary>
    ///     Opens an evaluator over real roots of a tree with deny patterns.
    /// </summary>
    /// <param name="tree">The tree; its root is the base folder.</param>
    /// <param name="mode">The link mode.</param>
    /// <param name="roots">The roots, files or folders.</param>
    /// <param name="patterns">The deny patterns.</param>
    /// <param name="primitives">The primitives, or <see langword="null"/> for the platform primitives.</param>
    /// <param name="allowHardLinks">True to allow hard-linked files.</param>
    /// <returns>The evaluator over the real roots; dispose it to close the roots.</returns>
    private static DisposableEvaluator OpenDenying(
        TestTree tree,
        LinkMode mode,
        string[] roots,
        string[] patterns,
        IFileSystemPrimitives? primitives = null,
        bool allowHardLinks = false)
    {
        var set = RootSet.Open(primitives ?? FileSystemPrimitives.ForCurrentPlatform(), tree.Root, roots, mode, false);
        return new DisposableEvaluator(new AccessEvaluator(set, allowHardLinks, deny: DenyRules.Create(patterns, set.Rules)));
    }

    /// <summary>
    ///     Opens an evaluator over scripted primitives with one root and deny patterns.
    /// </summary>
    /// <param name="primitives">The scripted primitives.</param>
    /// <param name="mode">The link mode.</param>
    /// <param name="root">The root, which is also the base.</param>
    /// <param name="patterns">The deny patterns.</param>
    /// <param name="allowHardLinks">True to allow hard-linked files.</param>
    /// <param name="acceptReduced">True to accept reduced guarantees.</param>
    /// <returns>The evaluator over the scripted roots; dispose it to close the roots.</returns>
    private static DisposableEvaluator OpenScripted(
        ScriptedPrimitives primitives,
        LinkMode mode,
        string root,
        string[] patterns,
        bool allowHardLinks = false,
        bool acceptReduced = false)
    {
        primitives.Existing.Add(root);
        var set = RootSet.Open(primitives, root, [root], mode, acceptReduced);
        return new DisposableEvaluator(new AccessEvaluator(set, allowHardLinks, deny: DenyRules.Create(patterns, set.Rules)));
    }

    /// <summary>
    ///     Builds both ends of a move over real folders.
    /// </summary>
    /// <param name="source">The source as written.</param>
    /// <param name="sourceFolder">The folder that holds the source.</param>
    /// <param name="sourceName">The source's name.</param>
    /// <param name="kind">The kind of the source entry.</param>
    /// <param name="destination">The destination as written.</param>
    /// <param name="destinationFolder">The destination's folder, or the deepest existing folder on its way.</param>
    /// <param name="destinationNames">The names below the destination folder.</param>
    /// <returns>The ends.</returns>
    private static MoveEnds Ends(
        string source,
        FsHandle sourceFolder,
        string sourceName,
        EntryKind kind,
        string destination,
        FsHandle destinationFolder,
        params string[] destinationNames) =>
        new(
            source,
            destination,
            null,
            [sourceName],
            new ChildMetadata(kind, new FileIdentity(1, 1), null, 1),
            null,
            destinationNames,
            null,
            false,
            sourceFolder,
            sourceName,
            destinationFolder,
            destinationNames);

    /// <summary>
    ///     Opens an evaluator over real roots of a tree.
    /// </summary>
    /// <param name="tree">The tree; its root is the base folder.</param>
    /// <param name="mode">The link mode.</param>
    /// <param name="roots">The roots, files or folders.</param>
    /// <returns>The evaluator over the real roots; dispose it to close the roots.</returns>
    private static DisposableEvaluator OpenOnTree(TestTree tree, LinkMode mode, string[] roots) =>
        new(new AccessEvaluator(RootSet.Open(FileSystemPrimitives.ForCurrentPlatform(), tree.Root, roots, mode, false)));

    /// <summary>
    ///     Opens a scripted scope with one root.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <param name="root">The root, which is also the base.</param>
    /// <returns>The evaluator over the scripted roots; dispose it to close the roots.</returns>
    private static DisposableEvaluator Open(LinkMode mode, PathRules rules, string root)
    {
        var primitives = new ScriptedPrimitives { Rules = rules };
        primitives.Existing.Add(root);
        var roots = RootSet.Open(primitives, root, mode == LinkMode.Follow ? [] : [root], mode, false);
        return new DisposableEvaluator(new AccessEvaluator(roots));
    }

    /// <summary>
    ///     Checks a written path the way the walker does: parse, resolve against the base, and decide.
    /// </summary>
    /// <param name="evaluator">The evaluator.</param>
    /// <param name="path">The written path.</param>
    /// <returns>The decision.</returns>
    private static PathDecision Check(AccessEvaluator evaluator, string path)
    {
        var parsed = PathSyntax.Parse(path, evaluator.Roots.Rules);
        var resolved = PathNormalizer.FaultOf(parsed.Form) == PathFault.None
            ? FsPath.Resolve(evaluator.Roots.BaseDirectory, path, evaluator.Roots.Rules)
            : null;
        return evaluator.CheckWritten(parsed, resolved, path);
    }

    /// <summary>
    ///     Checks a written path through a disposable evaluator.
    /// </summary>
    /// <param name="scope">The disposable evaluator.</param>
    /// <param name="path">The written path.</param>
    /// <returns>The decision.</returns>
    private static PathDecision Check(DisposableEvaluator scope, string path) => Check(scope.Evaluator, path);

    /// <summary>
    ///     An evaluator that closes its roots when disposed.
    /// </summary>
    /// <param name="Evaluator">The evaluator.</param>
    private sealed record DisposableEvaluator(AccessEvaluator Evaluator) : IDisposable
    {
        /// <summary>
        ///     Gets the roots.
        /// </summary>
        public RootSet Roots => Evaluator.Roots;

        /// <summary>
        ///     Decides on opened facts (see <see cref="AccessEvaluator.CheckOpened"/>).
        /// </summary>
        /// <param name="facts">The facts.</param>
        /// <param name="realPath">The real path.</param>
        /// <param name="walkRoot">The walk root.</param>
        /// <param name="requested">The requested segments.</param>
        /// <param name="intent">The intent.</param>
        /// <param name="input">The input.</param>
        /// <param name="requestedFromListing">True when the requested segments were read from a folder listing.</param>
        /// <returns>The decision.</returns>
        public PathDecision CheckOpened(EntryFacts facts, string? realPath, HeldRoot? walkRoot, IReadOnlyList<string>? requested, OpenIntent intent, string input, bool requestedFromListing = false) =>
            Evaluator.CheckOpened(facts, realPath, walkRoot, requested, intent, input, requestedFromListing);

        /// <summary>
        ///     Decides on a met link (see <see cref="AccessEvaluator.CheckLink"/>).
        /// </summary>
        /// <param name="input">The input.</param>
        /// <param name="linkPath">The written text through the link, or <see langword="null"/>.</param>
        /// <returns>The decision.</returns>
        public PathDecision CheckLink(string input, string? linkPath = null) => Evaluator.CheckLink(input, linkPath);

        /// <summary>
        ///     Closes the roots.
        /// </summary>
        public void Dispose() => Evaluator.Roots.Dispose();
    }
}
