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
    ///     every mode, before any other decision uses it: an over-long name is TooLong (a name that the native call
    ///     would truncate to another name must never reach it), and a name with a character that the rules of the
    ///     platform never allow, or an unpaired surrogate on Linux and macOS, is InvalidName.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckWritten_ComponentContract_RefusedInEveryMode()
    {
        // Arrange: Windows rules and POSIX rules, every link mode
        var overlongWindows = "secrets.txt" + new string('x', 32768);
        using var windowsFollow = Open(LinkMode.Follow, PathRules.Windows, @"C:\root");
        using var windowsWithin = Open(LinkMode.Within, PathRules.Windows, @"C:\root");
        using var windowsBlock = Open(LinkMode.Block, PathRules.Windows, @"C:\root");
        using var posixFollow = Open(LinkMode.Follow, PathRules.Posix, "/root");
        using var posixWithin = Open(LinkMode.Within, PathRules.Posix, "/root");
        using var posixBlock = Open(LinkMode.Block, PathRules.Posix, "/root");
        var windows = new[] { windowsFollow, windowsWithin, windowsBlock };
        var posix = new[] { posixFollow, posixWithin, posixBlock };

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
    /// <summary>
    ///     Validates that a name that has no valid text form is refused with the plain contract fault, whatever the
    ///     scope holds: under POSIX rules an unpaired surrogate (how bytes that are not valid UTF-8 are listed) is
    ///     InvalidName, an over-long name is TooLong, and a NUL is InvalidName; under Windows rules, which store any
    ///     sequence of code units, an unpaired surrogate satisfies the contract; an ordinary name is allowed.
    /// </summary>
    [Fact]
    public void AccessEvaluator_CheckName_NameWithoutTextForm_PlainContractFault()
    {
        // Arrange: POSIX rules and Windows rules
        using var posix = Open(LinkMode.Within, PathRules.Posix, "/root");
        using var windows = Open(LinkMode.Within, PathRules.Windows, @"C:\root");

        // Act
        var unpaired = posix.Evaluator.CheckName("a\uD800b", "docs/a?b");
        var overlong = posix.Evaluator.CheckName(new string('a', 256), "docs/long");
        var nul = posix.Evaluator.CheckName("a\0b", "docs/nul");
        var fine = posix.Evaluator.CheckName("a.txt", "docs/a.txt");
        var windowsUnpaired = windows.Evaluator.CheckName("a\uD800b", "docs/a?b");

        // Assert
        Assert.Equal(PathFault.InvalidName, unpaired.Fault);
        Assert.Equal(PathFault.TooLong, overlong.Fault);
        Assert.Equal(PathFault.InvalidName, nul.Fault);
        Assert.True(fine.IsAllowed);
        Assert.True(windowsUnpaired.IsAllowed);
        Assert.Throws<ArgumentNullException>(() => posix.Evaluator.CheckName(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => posix.Evaluator.CheckName("x", null!));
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
