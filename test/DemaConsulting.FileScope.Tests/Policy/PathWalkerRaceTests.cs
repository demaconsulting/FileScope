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
    ///     the held handle still names the original folder, which within mode reads and block mode refuses as changed
    ///     because its real path no longer spells the requested names (deterministic race injection on the component
    ///     walk).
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
            // block mode a moved folder makes the real path spell other names, which is refused as changed
            _output.WriteLine($"{mode}: swapped={swapped} pinned={pinned} outcome={outcome}");
            Assert.True(swapped || pinned, $"{mode}: injection point not reached");
            var expected = mode == LinkMode.Block && swapped ? "refused:Changed" : "read:INSIDE";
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
    ///     Validates that a hard link to an outside file whose inside name is removed before the first facts are read,
    ///     re-created before the real path is read, and removed again before the second facts are read is refused and
    ///     never read (deterministic race injection of the toggle that defeats a name check without a permanent
    ///     removed-name signal).
    /// </summary>
    /// <remarks>
    ///     Both fact readings report one link and the real path names a live inside name of the same file, so only a
    ///     change detected between the two readings (the inode change time on macOS, the permanent " (deleted)"
    ///     marker on Linux) can refuse it. Windows pins the opened name, so the removals fail there.
    /// </remarks>
    [Fact]
    public void PathWalkerRace_HardLinkNameToggledAroundRealPath_Refused()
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

                // The hooks are armed after the scope is created: remove, re-create, and remove the inside name around
                // the real path of the opened file
                var steps = new List<string>();
                primitives.Before = (operation, _) =>
                {
                    if (operation is not (PrimitiveOperation.GetInfo or PrimitiveOperation.GetRealPath) || steps.Count >= 3)
                    {
                        return;
                    }

                    try
                    {
                        bool done;
                        if (operation == PrimitiveOperation.GetRealPath)
                        {
                            done = LinkCreator.TryCreate(LinkKind.HardLink, tree.R("hl.txt"), tree.O("secret.txt"), false, out _);
                        }
                        else
                        {
                            File.Delete(tree.R("hl.txt"));
                            done = true;
                        }

                        steps.Add(operation + (done ? ":done" : ":blocked"));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Pinned (Windows) or already present: the step is recorded as blocked
                        steps.Add(operation + ":blocked");
                    }
                };

                // Act
                var outcome = scope.Outcome("hl.txt");

                // Assert: every injection point was reached, and the read was refused, never served
                _output.WriteLine($"{name}/{mode}: steps={string.Join(",", steps)} outcome={outcome}");
                Assert.True(steps.Count == 3, $"{name}/{mode}: injection points not reached ({string.Join(",", steps)})");
                Assert.True(outcome.StartsWith("refused:", StringComparison.Ordinal), $"{name}/{mode}: {outcome}");
                Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that on macOS a stale inside name that is confirmed while the attacker briefly re-creates it, with
    ///     the name removed before both fact readings, is refused because the file's change stamp moved between the
    ///     two readings (deterministic race injection of the interleaving the real race found on macOS CI).
    /// </summary>
    /// <remarks>
    ///     The real-path query cannot be interrupted between <c>proc_pidfdinfo</c> and its path
    ///     confirmation, so the test substitutes the query with what it reports in that interleaving: the inside name,
    ///     re-created as a link to the outside file at that moment. Both fact readings come from the real handle and
    ///     report one link, so only the change stamp can tell that a link was added and removed in between. macOS
    ///     only: Linux refuses the removed name by its permanent " (deleted)" marker instead of the coarser change
    ///     time, and Windows pins the opened name.
    /// </remarks>
    [Fact]
    public void PathWalkerRace_StaleNameConfirmedWhileRecreated_RefusedChanged()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange: root/hl.txt is a hard link to outside/secret.txt
                using var tree = new TestTree();
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                var injecting = new FaultInjectingPrimitives(platform);
                var primitives = new OneShotPrimitives(injecting);
                using var scope = tree.Open(mode, primitives, fast);

                // The inside name is removed before each fact reading, so both report one link
                var removals = 0;
                injecting.Before = (operation, _) =>
                {
                    if (operation == PrimitiveOperation.GetInfo && removals < 2)
                    {
                        File.Delete(tree.R("hl.txt"));
                        removals++;
                    }
                };

                // The attacker re-creates the inside name just as the stale name is confirmed
                primitives.NextGetRealPath = _ =>
                {
                    tree.HardLink("hl.txt", tree.O("secret.txt"));
                    return tree.R("hl.txt");
                };

                // Act
                var outcome = scope.Outcome("hl.txt");

                // Assert
                _output.WriteLine($"{name}/{mode}: removals={removals} outcome={outcome}");
                Assert.Equal(2, removals);
                Assert.True(outcome == "refused:Changed", $"{name}/{mode}: {outcome}");
                Assert.Empty(injecting.Leaked(scope.Roots.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that a hard link to an outside file whose inside name was removed before the first facts are read,
    ///     and whose stale inside name is still reported and confirmed as its real path, is refused as changed because
    ///     the name is looked up again in its synchronized folder without following links (deterministic race
    ///     injection of the macOS folder-swap attack).
    /// </summary>
    /// <remarks>
    ///     On macOS <c>proc_pidfdinfo</c> may report a stale name, and a confirmation by path follows a link in a folder
    ///     component: an attacker who swaps the parent folder <c>root/a</c> with a link to the outside folder at the
    ///     right moment makes the stale name <c>root/a/hl.txt</c> confirm as the held file. Both fact readings report
    ///     one link and the same change stamp, both real paths are equal and under the root, and the folder walk of the
    ///     settle finds the real folder, so only a lookup of the name in that folder sees that it is gone. The swap
    ///     cannot be timed on demand, so both real-path readings are answered with the stale name, as the swapped
    ///     confirmation reports it; the facts come from the real handle. Windows pins the opened name, so the removal
    ///     fails there and the file is refused as hard-linked.
    /// </remarks>
    [Fact]
    public void PathWalkerRace_StaleNameConfirmedThroughSwappedFolder_RefusedChanged()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange: root/a/hl.txt is a hard link to outside/secret.txt, below a real intermediate folder
                using var tree = new TestTree();
                tree.HardLink("a/hl.txt", tree.O("secret.txt"));
                var injecting = new FaultInjectingPrimitives(platform);
                var primitives = new OneShotPrimitives(injecting);
                using var scope = tree.Open(mode, primitives, fast);
                var stale = injecting.GetRealPath(scope.Roots.Roots[0].Handle) + tree.R("a/hl.txt")[tree.Root.Length..];

                // The inside name is removed after the walk opened the file and before its facts are read
                var fired = false;
                var removed = false;
                injecting.Before = (operation, _) =>
                {
                    if (operation == PrimitiveOperation.GetInfo && !fired)
                    {
                        fired = true;
                        removed = TryDelete(tree.R("a/hl.txt"));
                    }
                };

                // Both real-path readings report the stale inside name, as confirmed through the swapped folder
                primitives.NextGetRealPath = _ =>
                {
                    primitives.NextGetRealPath = _ => stale;
                    return stale;
                };

                // Act
                var outcome = scope.Outcome("a/hl.txt");

                // Assert: refused, never read; pinned platforms refuse the second link instead
                _output.WriteLine($"{name}/{mode}: removed={removed} outcome={outcome}");
                Assert.True(fired, $"{name}/{mode}: injection point not reached");
                Assert.True(outcome.StartsWith("refused:", StringComparison.Ordinal), $"{name}/{mode}: {outcome}");
                Assert.Empty(injecting.Leaked(scope.Roots.Roots[0].Handle));
                Assert.Equal(!platform.OpenedNamesPinned, removed);
                Assert.True(
                    outcome == (platform.OpenedNamesPinned ? "refused:HardLinkRefused" : "refused:Changed"),
                    $"{name}/{mode}: {outcome}");
            }
        }
    }

    /// <summary>
    ///     Validates that a stale inside name whose folder now holds another entry under that name (a new regular file,
    ///     or a symbolic link to the outside file) is refused as changed, because the entry found in the synchronized
    ///     folder is not the held file (deterministic race injection).
    /// </summary>
    /// <remarks>
    ///     The inside name is removed before the first facts and re-created as another entry while the folder is
    ///     synchronized; both real-path readings report the stale name. The lookup in the folder must neither accept a
    ///     different file nor follow a link to the held file. Windows pins the opened name, so the removal fails there,
    ///     nothing is synchronized, and the file is refused as hard-linked.
    /// </remarks>
    [Fact]
    public void PathWalkerRace_NameReplacedInSettledFolder_RefusedChanged()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                foreach (var replacement in new[] { "file", "symlink" })
                {
                    // Arrange: root/a/hl.txt is a hard link to outside/secret.txt
                    using var tree = new TestTree();
                    tree.HardLink("a/hl.txt", tree.O("secret.txt"));
                    var injecting = new FaultInjectingPrimitives(platform);
                    var primitives = new OneShotPrimitives(injecting);
                    using var scope = tree.Open(mode, primitives, fast);
                    var stale = injecting.GetRealPath(scope.Roots.Roots[0].Handle) + tree.R("a/hl.txt")[tree.Root.Length..];

                    // The inside name is removed before the first facts and replaced while the folder is synchronized
                    var removed = false;
                    var replaced = false;
                    injecting.Before = (operation, _) =>
                    {
                        if (operation == PrimitiveOperation.GetInfo && !removed)
                        {
                            removed = TryDelete(tree.R("a/hl.txt"));
                        }
                        else if (operation == PrimitiveOperation.SynchronizeFolder && removed && !replaced)
                        {
                            if (replacement == "file")
                            {
                                File.WriteAllText(tree.R("a/hl.txt"), TestTree.Inside);
                                replaced = true;
                            }
                            else
                            {
                                replaced = LinkCreator.TryCreate(LinkKind.SymbolicLinkFile, tree.R("a/hl.txt"), tree.O("secret.txt"), false, out _);
                            }
                        }
                    };
                    primitives.NextGetRealPath = _ =>
                    {
                        primitives.NextGetRealPath = _ => stale;
                        return stale;
                    };

                    // Act
                    var outcome = scope.Outcome("a/hl.txt");

                    // Assert
                    var label = $"{name}/{mode}/{replacement}";
                    _output.WriteLine($"{label}: removed={removed} replaced={replaced} outcome={outcome}");
                    Assert.Empty(injecting.Leaked(scope.Roots.Roots[0].Handle));
                    Assert.Equal(!platform.OpenedNamesPinned, replaced);
                    Assert.True(
                        outcome == (platform.OpenedNamesPinned ? "refused:HardLinkRefused" : "refused:Changed"),
                        $"{label}: {outcome}");
                }
            }
        }
    }

    /// <summary>
    ///     Validates that an entry opened for its facts whose name is renamed away (and optionally replaced by another
    ///     file) after the walk opened it is refused as changed, for a single-link file and for a hard-linked file whose
    ///     other link was removed (so one link is left), because a facts handle does not pin its name, so the settled
    ///     lookup in the folder must show that the name is not the held file (deterministic race injection).
    /// </summary>
    /// <remarks>
    ///     A Windows handle opened for its facts requests no data access, so it registers no share access and the rename
    ///     succeeds there too; the entry would pass on the pinned fast path, with its link count unchanged and a stale
    ///     real path. The real-path readings are answered with the original name, as a stale or swapped confirmation
    ///     reports it; the facts come from the real handle. Every platform must refuse the entry as
    ///     <see cref="PathFault.Changed"/>.
    /// </remarks>
    [Fact]
    public void PathWalkerRace_FactsOpenedNameRenamedOrReplaced_RefusedChanged()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                foreach (var hardLinked in new[] { false, true })
                {
                    foreach (var replaced in new[] { false, true })
                    {
                        // Arrange: root/a/t.txt is a single-link file, or a hard link to outside/secret.txt whose outside
                        // link is removed with the rename, so one link is left (hard links are not allowed)
                        using var tree = new TestTree();
                        if (hardLinked)
                        {
                            tree.HardLink("a/t.txt", tree.O("secret.txt"));
                        }
                        else
                        {
                            tree.Write("a/t.txt");
                        }

                        var injecting = new FaultInjectingPrimitives(platform);
                        var primitives = new OneShotPrimitives(injecting);
                        using var scope = tree.Open(mode, primitives, fast);
                        var stale = injecting.GetRealPath(scope.Roots.Roots[0].Handle) + tree.R("a/t.txt")[tree.Root.Length..];

                        // The name is renamed away before the first facts and, optionally, replaced while the folder is
                        // synchronized
                        var renamed = false;
                        var replacedNow = false;
                        injecting.Before = (operation, _) =>
                        {
                            if (operation == PrimitiveOperation.GetInfo && !renamed)
                            {
                                renamed = TryMove(tree.R("a/t.txt"), tree.R("a/moved.txt"));
                                if (hardLinked)
                                {
                                    File.Delete(tree.O("secret.txt"));
                                }
                            }
                            else if (operation == PrimitiveOperation.SynchronizeFolder && renamed && replaced && !replacedNow)
                            {
                                File.WriteAllText(tree.R("a/t.txt"), TestTree.Inside);
                                replacedNow = true;
                            }
                        };
                        primitives.NextGetRealPath = _ =>
                        {
                            primitives.NextGetRealPath = _ => stale;
                            return stale;
                        };

                        // Act
                        var result = scope.Walker.TryOpen("a/t.txt", OpenIntent.Facts);
                        var label = $"{name}/{mode}/hardLinked={hardLinked}/replaced={replaced}";
                        _output.WriteLine($"{label}: renamed={renamed} replaced={replacedNow} decision={result.Decision}");
                        result.Handle?.Dispose();

                        // Assert: the facts handle never pins its name, so the rename always succeeds, and nothing is accepted
                        Assert.True(renamed, label);
                        Assert.False(result.Decision.IsAllowed, label);
                        Assert.Equal(PathFault.Changed, result.Decision.Fault);
                        Assert.Empty(injecting.Leaked(scope.Roots.Roots[0].Handle));
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Moves a file, reporting false when the platform refuses.
    /// </summary>
    /// <param name="from">The file.</param>
    /// <param name="to">The new name.</param>
    /// <returns>True when the file was moved.</returns>
    private static bool TryMove(string from, string to)
    {
        try
        {
            File.Move(from, to);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Validates that a file system mounted over a folder after the walk passed it, before the folder is settled, is
    ///     refused with NetworkRefused: the folders of the settled chain are classified again, because the folder lock the
    ///     settle step relies on serializes only local changes (deterministic race injection).
    /// </summary>
    /// <remarks>
    ///     The first classification of root/a, by the walk, reports the real (local) file system; every later one reports
    ///     an unknown file system, as when FUSE or a network file system is mounted on root/a in between. Windows pins
    ///     the opened name and needs no settle step, so the walk's classification is the only one there and the file is
    ///     read.
    /// </remarks>
    [Fact]
    public void PathWalkerRace_FileSystemMountedOverSettledFolder_RefusedNetworkRefused()
    {
        foreach (var (name, platform, _) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange: root/a/f.txt, walked component by component so the walk classifies root/a first
                using var tree = new TestTree();
                tree.Write("a/f.txt");
                var folder = tree.R("a");
                var classifications = 0;
                var injecting = new FaultInjectingPrimitives(platform)
                {
                    MapLocality = (real, locality) =>
                        !string.Equals(real, folder, StringComparison.OrdinalIgnoreCase) || ++classifications == 1
                            ? locality
                            : FileSystemLocality.Unknown,
                };
                using var scope = tree.Open(mode, injecting, useKernelFastPath: false);

                // Act
                var outcome = scope.Outcome("a/f.txt");

                // Assert
                var label = $"{name}/{mode}";
                _output.WriteLine($"{label}: classifications={classifications} outcome={outcome}");
                Assert.True(
                    outcome == (platform.OpenedNamesPinned ? "read:INSIDE" : "refused:NetworkRefused"),
                    $"{label}: {outcome}");
                Assert.Empty(injecting.Leaked(scope.Roots.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that, with reduced guarantees accepted, a read whose settled folder had a file system that is not
    ///     local mounted over it after the walk passed it is allowed only with the reduced marker, although the root and
    ///     every folder the walk itself classified were local (deterministic race injection).
    /// </summary>
    /// <remarks>
    ///     This is the crossing that the scope's race-safety report cannot show: the scope was created on a local root and
    ///     keeps reporting race safety, so the read itself must report that it ran with reduced guarantees. Windows pins
    ///     the opened name and needs no settle step, so there the walk's local classification is the only one and the
    ///     read is not marked.
    /// </remarks>
    [Fact]
    public void PathWalkerRace_FileSystemMountedOverSettledFolderAccepted_MarkedReduced()
    {
        foreach (var (name, platform, _) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange: root/a/f.txt, walked component by component so the walk classifies root/a first
                using var tree = new TestTree();
                tree.Write("a/f.txt");
                var folder = tree.R("a");
                var classifications = 0;
                var injecting = new FaultInjectingPrimitives(platform)
                {
                    MapLocality = (real, locality) =>
                        !string.Equals(real, folder, StringComparison.OrdinalIgnoreCase) || ++classifications == 1
                            ? locality
                            : FileSystemLocality.Unknown,
                };
                using var scope = tree.Open(mode, injecting, useKernelFastPath: false, acceptReducedGuarantees: true);

                // Act
                var result = scope.Walker.TryOpen("a/f.txt", OpenIntent.ReadFile);
                result.Handle?.Dispose();

                // Assert
                var label = $"{name}/{mode}";
                _output.WriteLine($"{label}: classifications={classifications} reduced={result.Decision.ReducedGuarantees}");
                Assert.True(scope.Roots.HasRaceSafety, label);
                Assert.True(result.Decision.IsAllowed, label);
                Assert.Equal(!platform.OpenedNamesPinned, result.Decision.ReducedGuarantees);
                Assert.Empty(injecting.Leaked(scope.Roots.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that a read whose settled folder had a local file system mounted over it after the walk passed it
    ///     (a bind mount placed on root/a between the walk and the settle step) is refused with MountCrossing, with and
    ///     without reduced guarantees accepted, although every folder the walk itself passed was on the root's mount
    ///     (deterministic race injection).
    /// </summary>
    /// <remarks>
    ///     The mount of root/a is flipped right after the final name is opened, so the walk saw one mount and the settled
    ///     chain sees another. Windows pins the opened name and needs no settle step (and has no mount a walk could
    ///     cross), so there the file is read.
    /// </remarks>
    [Fact]
    public void PathWalkerRace_MountOverSettledFolder_RefusedMountCrossing()
    {
        foreach (var (name, platform, _) in PrimitiveMatrix.Native)
        {
            foreach (var (mode, accept) in new[] { (LinkMode.Within, false), (LinkMode.Block, false), (LinkMode.Within, true), (LinkMode.Block, true) })
            {
                // Arrange: root/a/f.txt, walked component by component; root/a moves to another mount once f.txt is open
                using var tree = new TestTree();
                tree.Write("a/f.txt");
                var mounted = false;
                var otherMount = FaultInjectingPrimitives.OtherMountAt(tree.R("a"));
                var injecting = new FaultInjectingPrimitives(platform)
                {
                    MapMountId = (real, mount) => mounted ? otherMount(real, mount) : mount,
                    After = (operation, argument) => mounted |= operation == PrimitiveOperation.OpenChild && argument == "f.txt",
                };
                using var scope = tree.Open(mode, injecting, useKernelFastPath: false, acceptReducedGuarantees: accept);

                // Act
                var outcome = scope.Outcome("a/f.txt");

                // Assert
                var label = $"{name}/{mode}/accept={accept}";
                _output.WriteLine($"{label}: outcome={outcome}");
                Assert.True(
                    outcome == (platform.OpenedNamesPinned ? "read:INSIDE" : "refused:MountCrossing"),
                    $"{label}: {outcome}");
                Assert.Empty(injecting.Leaked(scope.Roots.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that a link count of one read while a removal of the opened inside name is still in progress (the
    ///     kernel drops the count before the name leaves its name cache) is refused, because the folder of the name is
    ///     synchronized before the facts and the real path are read again (deterministic race injection).
    /// </summary>
    /// <remarks>
    ///     The in-progress state cannot be produced on demand, so the first fact reading reports what it shows: one
    ///     link while the inside name still reads as live. The removal then completes inside the synchronization, as the
    ///     folder lock makes it do. Windows pins the opened name, so it needs no synchronization and the second reading
    ///     shows the second link.
    /// </remarks>
    [Fact]
    public void PathWalkerRace_RemovalInProgressAtFirstFacts_RefusedChanged()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange: root/hl.txt is a hard link to outside/secret.txt
                using var tree = new TestTree();
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                var injecting = new FaultInjectingPrimitives(platform);
                var primitives = new OneShotPrimitives(injecting);
                using var scope = tree.Open(mode, primitives, fast);

                // The first facts show one link while the real path still shows the inside name as live (macOS could
                // otherwise report the outside name of the two-link file); the removal completes when the folder is
                // synchronized
                var synchronized = false;
                var insideReal = injecting.GetRealPath(scope.Roots.Roots[0].Handle) + tree.R("hl.txt")[tree.Root.Length..];
                primitives.NextGetInfo = handle => injecting.GetInfo(handle) with { LinkCount = 1 };
                primitives.NextGetRealPath = _ => insideReal;
                injecting.Before = (operation, _) =>
                {
                    if (operation == PrimitiveOperation.SynchronizeFolder && !synchronized)
                    {
                        synchronized = true;
                        File.Delete(tree.R("hl.txt"));
                    }
                };

                // Act
                var outcome = scope.Outcome("hl.txt");

                // Assert
                _output.WriteLine($"{name}/{mode}: synchronized={synchronized} outcome={outcome}");
                Assert.Equal(!platform.OpenedNamesPinned, synchronized);
                Assert.True(outcome == "refused:Changed", $"{name}/{mode}: {outcome}");
                Assert.Empty(injecting.Leaked(scope.Roots.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that a file with several allowed hard links whose reported real path moves from one of its inside
    ///     names to another between the two readings is decided on the last reading, not refused as changed.
    /// </summary>
    /// <remarks>
    ///     macOS reports whichever name of a hard-linked file its name cache last saw, and background processes such as
    ///     the indexer look files up by name, so the reported name can move between two readings of one handle. Only a
    ///     decision that relies on a single link needs the two names to agree; macOS CI refused this case as changed
    ///     while the walker compared them for every decision.
    /// </remarks>
    [Fact]
    public void PathWalkerRace_HardLinkedRealPathMovesBetweenReadings_DecidesOnLast()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange: two inside names of one file, hard links allowed; the first reading reports the other name
                using var tree = new TestTree();
                tree.Write("a.txt");
                tree.HardLink("b.txt", tree.R("a.txt"));
                var primitives = new OneShotPrimitives(platform);
                using var scope = tree.Open(mode, primitives, fast, allowHardLinks: true);
                var realA = primitives.GetRealPath(scope.Roots.Roots[0].Handle) + tree.R("a.txt")[tree.Root.Length..];
                primitives.NextGetRealPath = _ => realA;

                // Act
                var outcome = scope.Outcome("b.txt");

                // Assert
                _output.WriteLine($"{name}/{mode}: outcome={outcome}");
                Assert.True(outcome == "read:INSIDE", $"{name}/{mode}: {outcome}");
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
    ///     Validates that a file root whose name is swapped for a link to an outside file at every hook of a walk is never
    ///     read through the link: the walk either reads the original file or refuses, with LinkRefused in the block mode
    ///     and OutsideRoots in the within mode (deterministic race injection at each primitive call).
    /// </summary>
    [Fact]
    public void PathWalkerRace_FileRootLeafSwappedForLinkAtEachHook_RefusedOrOriginal()
    {
        RunFileRootSwapAtEachHook(
            "link",
            tree => tree.SymbolicLink("README.md", tree.O("secret.txt")),
            mode => mode == LinkMode.Block ? "refused:LinkRefused" : "refused:OutsideRoots");
    }

    /// <summary>
    ///     Swaps the file root's name at the first, second, and every later primitive call of one read until the swap point
    ///     is beyond the last call, and checks that nothing outside is ever read and that a swap before the name is opened
    ///     is refused with the expected fault.
    /// </summary>
    /// <param name="label">The row label.</param>
    /// <param name="replace">Puts the replacement in place of the deleted root file.</param>
    /// <param name="expectedFault">The outcome a swap before the name is opened must produce, per link mode.</param>
    private void RunFileRootSwapAtEachHook(string label, Action<TestTree> replace, Func<LinkMode, string> expectedFault)
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
            {
                var outcomes = new HashSet<string>();
                for (var point = 0; point < 200; point++)
                {
                    // Arrange: swap the name at the point-th primitive call of the read
                    using var tree = new TestTree();
                    tree.Write("README.md", "ROOT-FILE");
                    var primitives = new FaultInjectingPrimitives(platform);
                    using var scope = tree.OpenRoots(mode, ["README.md"], primitives, fast);
                    var calls = 0;
                    var fired = false;
                    primitives.Before = (_, _) =>
                    {
                        if (!fired && calls++ == point)
                        {
                            fired = true;
                            if (TryDelete(tree.R("README.md")))
                            {
                                replace(tree);
                            }
                        }
                    };

                    // Act
                    var outcome = Attempt(() => scope.Outcome("README.md"));
                    if (!fired)
                    {
                        break;
                    }

                    // Assert: only the original file or a refusal; never the outside content
                    outcomes.Add(outcome);
                    Assert.True(
                        outcome == "read:ROOT-FILE" || outcome.StartsWith("refused:", StringComparison.Ordinal) || outcome.StartsWith("error:", StringComparison.Ordinal),
                        $"{label}/{name}/{mode}/{point}: {outcome}");
                    Assert.Equal("f.txt=SECRET;secret.txt=SECRET", tree.OutsideSnapshot());
                }

                _output.WriteLine($"{label}/{name}/{mode}: {string.Join(",", outcomes.Order())}");
                Assert.Contains(expectedFault(mode), outcomes);
            }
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
    ///     Deletes a file, reporting false when the platform refuses because the file is open (Windows pins the opened
    ///     name of a held file).
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>True when the file is gone.</returns>
    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return !File.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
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

    /// <summary>
    ///     Primitives that pass every call through, except that the next fact or real-path query can be answered once by
    ///     a callback, to stand for a kernel state that cannot be produced on demand at the point under test.
    /// </summary>
    /// <param name="inner">The primitives every call goes to.</param>
    private sealed class OneShotPrimitives(IFileSystemPrimitives inner) : IFileSystemPrimitives
    {
        /// <summary>
        ///     Gets or sets the callback that answers the next fact query instead of the inner primitives, once.
        /// </summary>
        public Func<FsHandle, EntryFacts>? NextGetInfo { get; set; }

        /// <summary>
        ///     Gets or sets the callback that answers the next real-path query instead of the inner primitives, once.
        /// </summary>
        public Func<FsHandle, string?>? NextGetRealPath { get; set; }

        /// <inheritdoc/>
        public PrimitiveCapabilities Capabilities => inner.Capabilities;

        /// <inheritdoc/>
        public bool HardLinkPathsAmbiguous => inner.HardLinkPathsAmbiguous;

        /// <inheritdoc/>
        public PathRules Rules => inner.Rules;

        /// <inheritdoc/>
        public bool OpenedNamesPinned => inner.OpenedNamesPinned;

        /// <inheritdoc/>
        public bool PinsOpenedName(OpenIntent intent) => inner.PinsOpenedName(intent);

        /// <inheritdoc/>
        public FsHandle OpenRoot(string fullyQualifiedPath) => inner.OpenRoot(fullyQualifiedPath);

        /// <inheritdoc/>
        public FsHandle ReopenDirectory(FsHandle folder) => inner.ReopenDirectory(folder);

        /// <inheritdoc/>
        public ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent) => inner.OpenChild(folder, name, intent);

        /// <inheritdoc/>
        public string? ReadLink(FsHandle folder, string name) => inner.ReadLink(folder, name);

        /// <inheritdoc/>
        public KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent) =>
            inner.TryKernelResolve(root, relative, mode, intent);

        /// <inheritdoc/>
        public EntryFacts GetInfo(FsHandle handle)
        {
            var answer = NextGetInfo;
            NextGetInfo = null;
            return answer is null ? inner.GetInfo(handle) : answer(handle);
        }

        /// <inheritdoc/>
        public FileSystemLocality GetLocality(FsHandle handle) => inner.GetLocality(handle);

        /// <inheritdoc/>
        public ulong? GetMountId(FsHandle handle) => inner.GetMountId(handle);

        /// <inheritdoc/>
        public string? GetRealPath(FsHandle handle)
        {
            var answer = NextGetRealPath;
            NextGetRealPath = null;
            return answer is null ? inner.GetRealPath(handle) : answer(handle);
        }

        /// <inheritdoc/>
        public IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder) => inner.ListNames(folder);

        /// <inheritdoc/>
        public void SynchronizeFolder(FsHandle folder) => inner.SynchronizeFolder(folder);

        /// <inheritdoc/>
        public CreateResult CreateFile(FsHandle folder, string name, CreatePermissions permissions) => inner.CreateFile(folder, name, permissions);

        /// <inheritdoc/>
        public ChangeStatus CreateFolder(FsHandle folder, string name) => inner.CreateFolder(folder, name);

        /// <inheritdoc/>
        public void ReplaceName(FsHandle folder, FsHandle source, string sourceName, string destinationName) =>
            inner.ReplaceName(folder, source, sourceName, destinationName);

        /// <inheritdoc/>
        public ChangeStatus MoveName(
            FsHandle sourceFolder,
            string sourceName,
            FsHandle destinationFolder,
            string destinationName,
            ChildMetadata expectedSource,
            ChildMetadata? replacing) =>
            inner.MoveName(sourceFolder, sourceName, destinationFolder, destinationName, expectedSource, replacing);

        /// <inheritdoc/>
        public void FlushFile(FsHandle file) => inner.FlushFile(file);

        /// <inheritdoc/>
        public void FlushFolder(FsHandle folder) => inner.FlushFolder(folder);

        /// <inheritdoc/>
        public ChangeStatus DeleteChild(FsHandle folder, string name) => inner.DeleteChild(folder, name);

        /// <inheritdoc/>
        public ChangeStatus DeleteName(FsHandle folder, string name, ChildMetadata expected) => inner.DeleteName(folder, name, expected);

        /// <inheritdoc/>
        public ChangeStatus DeleteTreeEntry(FsHandle folder, string name) => inner.DeleteTreeEntry(folder, name);

        /// <inheritdoc/>
        public ChangeStatus DeleteEmptyFolder(FsHandle folder, string name) => inner.DeleteEmptyFolder(folder, name);

        /// <inheritdoc/>
        public ChangeStatus DeleteOpened(FsHandle folder, string name, FsHandle entry, EntryFacts expected) =>
            inner.DeleteOpened(folder, name, entry, expected);

        /// <inheritdoc/>
        public UnixFileMode? GetPermissions(FsHandle handle) => inner.GetPermissions(handle);

        /// <inheritdoc/>
        public void SetPermissions(FsHandle handle, UnixFileMode mode) => inner.SetPermissions(handle, mode);

        /// <inheritdoc/>
        public ChildMetadata? StatChild(FsHandle folder, string name) => inner.StatChild(folder, name);
    }
}
