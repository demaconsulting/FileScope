namespace DemaConsulting.FileScope.Tests.Policy;

/// <summary>
///     Race tests of the Scope unit's changes: deterministic race injection at exact points of a write, an exclusive
///     creation, and a deletion, and real races against an attacker thread, proving that a swap between check and use
///     never creates, changes, or deletes anything outside the roots.
/// </summary>
/// <remarks>
///     Deterministic tests use <see cref="FaultInjectingPrimitives"/> hooks to swap an entry on the calling thread at the
///     exact moment under test; on Windows a held folder or file is pinned, so the swap itself may fail, which is equally
///     safe. Real-race tests assert safety only (outside folder unchanged) and report outcome counts in the test output.
/// </remarks>
public class ScopeRaceTests
{
    /// <summary>The outcomes a contained change may have when a folder on its way is swapped for a link.</summary>
    private static readonly string[] SafeOutcomes =
        ["written", "refused:OutsideRoots", "refused:LinkRefused", "refused:NotFound", "refused:Changed"];

    /// <summary>The test output for race reports.</summary>
    private readonly ITestOutputHelper _output;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ScopeRaceTests"/> class.
    /// </summary>
    /// <param name="output">The test output.</param>
    public ScopeRaceTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    ///     Validates that the destination folder of a write replaced by a link to the outside at each step of the write
    ///     (before it is opened, before the temporary file is created, before the replacement) is refused or written in the
    ///     folder that was verified, never outside (deterministic race injection).
    /// </summary>
    [Fact]
    public void ScopeRace_WriteFile_ParentSwappedAtEachStep_NeverWritesOutside()
    {
        var hooks = new (PrimitiveOperation Operation, string? Argument)[]
        {
            (PrimitiveOperation.KernelResolve, null), (PrimitiveOperation.OpenChild, "a"), (PrimitiveOperation.CreateFile, null),
            (PrimitiveOperation.ReplaceName, null),
        };
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                foreach (var hook in hooks)
                {
                    // Arrange: root/a is moved away and replaced by a link to the outside at the hook
                    using var tree = new TestTree();
                    tree.Write("a/keep.txt");
                    var before = tree.OutsideSnapshot();
                    var primitives = new FaultInjectingPrimitives(platform);
                    using var scope = tree.OpenScope(mode, primitives, fast);
                    Arm(primitives, hook, () => SwapForLink(tree, "a"));

                    // Act
                    var outcome = scope.WriteOutcome("a/out.txt", "W");

                    // Assert
                    var label = $"{name}/{mode} at {hook.Operation}({hook.Argument}): {outcome}";
                    _output.WriteLine(label);
                    Assert.Contains(outcome, SafeOutcomes);
                    Assert.Equal(before, tree.OutsideSnapshot());
                    Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that the destination folder of a replacement stream replaced by a link to the outside at each step of
    ///     the open (before it is opened, before the temporary file is created, before the replacement) is refused or
    ///     opened in the folder that was verified, never outside (deterministic race injection).
    /// </summary>
    [Fact]
    public void ScopeRace_CreateOrReplace_FolderSwappedForLinkToOutside_NothingOutsideChanged()
    {
        var hooks = new (PrimitiveOperation Operation, string? Argument)[]
        {
            (PrimitiveOperation.KernelResolve, null), (PrimitiveOperation.OpenChild, "a"), (PrimitiveOperation.CreateFile, null),
            (PrimitiveOperation.ReplaceName, null),
        };
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                foreach (var hook in hooks)
                {
                    // Arrange: root/a is moved away and replaced by a link to the outside at the hook
                    using var tree = new TestTree();
                    tree.Write("a/keep.txt");
                    var before = tree.OutsideSnapshot();
                    var primitives = new FaultInjectingPrimitives(platform);
                    using var scope = tree.OpenScope(mode, primitives, fast);
                    Arm(primitives, hook, () => SwapForLink(tree, "a"));

                    // Act
                    var opened = scope.TryCreateOrReplace("a/out.log", out var stream, out var decision);
                    if (stream is not null)
                    {
                        stream.Write("W"u8);
                        stream.Dispose();
                    }

                    // Assert
                    var label = $"{name}/{mode} at {hook.Operation}({hook.Argument}): {opened} {decision.Fault}";
                    _output.WriteLine(label);
                    Assert.Contains(opened ? "written" : "refused:" + decision.Fault, SafeOutcomes);
                    Assert.Equal(before, tree.OutsideSnapshot());
                    Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a link retargeted to an outside file at each step of a write through it at Within (before the
    ///     link is read, before the temporary file is created, before the replacement) is refused or written to the
    ///     in-root target that was verified, never outside, and that the target's folder swapped for a link to the
    ///     outside at those steps is written in the folder that was verified (deterministic race injection).
    /// </summary>
    [Fact]
    public void ScopeRace_WriteThroughLink_RetargetedOrTargetFolderSwapped_NeverWritesOutside()
    {
        var hooks = new (PrimitiveOperation Operation, string? Argument)[]
        {
            (PrimitiveOperation.ReadLink, "latest"), (PrimitiveOperation.CreateFile, null), (PrimitiveOperation.ReplaceName, null),
        };
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var swapFolder in new[] { false, true })
            {
                foreach (var hook in hooks)
                {
                    // Arrange: root/latest -> root/real/v1.txt; at the hook the link is retargeted to the outside file,
                    // or root/real is moved away and replaced by a link to the outside
                    using var tree = new TestTree();
                    tree.Write("real/v1.txt", "V1");
                    tree.SymbolicLink("latest", tree.R("real/v1.txt"));
                    var before = tree.OutsideSnapshot();
                    var primitives = new FaultInjectingPrimitives(platform);
                    using var scope = tree.OpenScope(LinkMode.Within, primitives, fast);
                    Arm(primitives, hook, () =>
                    {
                        if (swapFolder)
                        {
                            SwapForLink(tree, "real");
                        }
                        else
                        {
                            File.Delete(tree.R("latest"));
                            tree.SymbolicLink("latest", tree.O("secret.txt"));
                        }
                    });

                    // Act
                    var outcome = scope.WriteOutcome("latest", "W");

                    // Assert
                    var label = $"{name}/swapFolder={swapFolder} at {hook.Operation}({hook.Argument}): {outcome}";
                    _output.WriteLine(label);
                    Assert.Contains(outcome, SafeOutcomes);
                    Assert.Equal(before, tree.OutsideSnapshot());
                    Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a link to the outside planted at the final name just before a write is refused (Block, Within)
    ///     or replaced as a name (Follow) and never written through (deterministic race injection): the final name is
    ///     looked at once before the temporary file is created and decided again when its metadata is inspected.
    /// </summary>
    [Fact]
    public void ScopeRace_WriteFile_LinkPlantedAtFinalNameBeforeInspection_NeverWritesOutside()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange: root/out.txt exists; at the first inspection of its name it becomes a link to the outside file
                using var tree = new TestTree();
                tree.Write("out.txt", "OLD");
                var before = tree.OutsideSnapshot();
                var primitives = new FaultInjectingPrimitives(platform);
                using var scope = tree.OpenScope(mode, primitives, fast);
                var armed = true;
                primitives.After = (operation, argument) =>
                {
                    if (armed && operation == PrimitiveOperation.StatChild && argument == "out.txt")
                    {
                        armed = false;
                        File.Delete(tree.R("out.txt"));
                        tree.SymbolicLink("out.txt", tree.O("secret.txt"));
                    }
                };

                // Act
                var outcome = scope.WriteOutcome("out.txt", "W");

                // Assert: a link that appears after the name was looked at is refused when the name is inspected
                var label = $"{name}/{mode}: {outcome}";
                _output.WriteLine(label);
                Assert.Contains(outcome, SafeOutcomes);
                Assert.Equal(before, tree.OutsideSnapshot());
                Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that a link to the outside planted at the final name just before an exclusive creation is reported as
    ///     existing and never followed (deterministic race injection).
    /// </summary>
    [Fact]
    public void ScopeRace_CreateNew_LinkPlantedBeforeCreate_ExistsNeverFollowed()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange: just before the creation, root/n.txt becomes a folder link to the outside
                using var tree = new TestTree();
                var before = tree.OutsideSnapshot();
                var primitives = new FaultInjectingPrimitives(platform);
                using var scope = tree.OpenScope(mode, primitives, fast);
                Arm(primitives, (PrimitiveOperation.CreateFile, "n.txt"), () => tree.FolderLink("n.txt", tree.Outside));

                // Act
                var created = scope.TryCreateNew("n.txt", out var stream, out var decision);
                stream?.Dispose();

                // Assert
                Assert.False(created, $"{name}/{mode}");
                Assert.Equal(PathFault.Exists, decision.Fault);
                Assert.Equal(before, tree.OutsideSnapshot());
                Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that a parent folder swapped for a link just before the deletion never makes it delete outside: the
    ///     name is removed relative to the folder that was verified (deterministic race injection). A name swapped after
    ///     its decision is the next test.
    /// </summary>
    [Fact]
    public void ScopeRace_Delete_ParentSwappedBeforeDelete_NeverDeletesOutside()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange: root/a/f.txt has the same name as outside/f.txt
                using var tree = new TestTree();
                tree.Write("a/f.txt");
                var before = tree.OutsideSnapshot();
                var primitives = new FaultInjectingPrimitives(platform);
                using var scope = tree.OpenScope(mode, primitives, fast);
                Arm(primitives, (PrimitiveOperation.DeleteName, "f.txt"), () => SwapForLink(tree, "a"));

                // Act
                var deleted = scope.TryDelete("a/f.txt", out var decision);

                // Assert
                var label = $"{name}/{mode}: {deleted} {decision.Fault}";
                _output.WriteLine(label);
                Assert.True(deleted, label);
                Assert.Equal(before, tree.OutsideSnapshot());
                Assert.True(Directory.Exists(tree.Outside), label);
                Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that a final name that no longer holds the entry its decision was made on is never removed: swapped
    ///     for a link to the outside, for another file, or given a hard link after the decision read it, the deletion is
    ///     refused as <see cref="PathFault.Changed"/> (on Windows the handle that deletes proves it, on Linux and macOS the
    ///     name is read again immediately before the removal), the swapped entry is still there, and the outside is
    ///     untouched (deterministic race injection).
    /// </summary>
    [Fact]
    public void ScopeRace_Delete_NameSwappedAfterDecision_ChangedNothingRemoved()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // The original is kept under another name, so no entry can reuse its identity (ext4 reuses inodes)
                var scenarios = new (string Name, Action<TestTree> Swap, Func<TestTree, bool> Kept)[]
                {
                    ("link", t => { File.Move(t.R("a/f.txt"), t.R("a/f.keep")); t.FolderLink("a/f.txt", t.Outside); }, t => new DirectoryInfo(t.R("a/f.txt")).LinkTarget is not null),
                    ("other-file", t => { File.Move(t.R("a/f.txt"), t.R("a/f.keep")); File.WriteAllText(t.R("a/f.txt"), "OTHER"); }, t => File.ReadAllText(t.R("a/f.txt")) == "OTHER"),
                    ("hard-link", t => t.HardLink("a/second.txt", t.R("a/f.txt")), t => File.Exists(t.R("a/f.txt")) && File.Exists(t.R("a/second.txt"))),
                };
                foreach (var (scenario, swap, kept) in scenarios)
                {
                    // Arrange: the decision reads the name; the swap runs right after that read, before the removal
                    using var tree = new TestTree();
                    tree.Write("a/f.txt", "F");
                    var before = tree.OutsideSnapshot();
                    var primitives = new FaultInjectingPrimitives(platform);
                    using var scope = tree.OpenScope(mode, primitives, fast);
                    ArmAfter(primitives, (PrimitiveOperation.StatChild, "f.txt"), () => swap(tree));

                    // Act
                    var deleted = scope.TryDelete("a/f.txt", out var decision);

                    // Assert
                    var label = $"{name}/{mode}/{scenario}: {deleted} {decision.Fault}";
                    _output.WriteLine(label);
                    Assert.False(deleted, label);
                    Assert.Equal(PathFault.Changed, decision.Fault);
                    Assert.True(kept(tree), label);
                    Assert.Equal(before, tree.OutsideSnapshot());
                    Assert.True(Directory.Exists(tree.Outside), label);
                    Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that an empty folder swapped for a link to the outside just before its removal is refused as a link
    ///     and kept, and that a parent folder swapped for a link just before the removal never makes it remove a folder
    ///     outside: the name is removed relative to the folder that was verified (deterministic race injection).
    /// </summary>
    [Fact]
    public void ScopeRace_DeleteEmptyFolder_NameOrParentSwappedBeforeDelete_NeverDeletesOutside()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                foreach (var swapParent in new[] { false, true })
                {
                    // Arrange: root/a/e and outside/e are empty folders of the same name
                    using var tree = new TestTree();
                    tree.Folder("a/e");
                    Directory.CreateDirectory(tree.O("e"));
                    var before = tree.OutsideSnapshot();
                    var primitives = new FaultInjectingPrimitives(platform);
                    using var scope = tree.OpenScope(mode, primitives, fast);
                    Arm(primitives, (PrimitiveOperation.DeleteEmptyFolder, "e"), () =>
                    {
                        if (swapParent)
                        {
                            SwapForLink(tree, "a");
                        }
                        else
                        {
                            Directory.Delete(tree.R("a/e"));
                            tree.FolderLink("a/e", tree.O("e"));
                        }
                    });

                    // Act
                    var deleted = scope.TryDeleteEmptyFolder("a/e", out var decision);

                    // Assert: a swapped name is refused as a link; a swapped parent is deleted where it was verified
                    var label = $"{name}/{mode}/swapParent={swapParent}: {deleted} {decision.Fault}";
                    _output.WriteLine(label);
                    Assert.Equal(swapParent, deleted);
                    Assert.Equal(swapParent ? PathFault.None : PathFault.LinkRefused, decision.Fault);
                    Assert.True(Directory.Exists(tree.O("e")), label);
                    Assert.Equal(before, tree.OutsideSnapshot());
                    Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that an inspected file whose name is swapped for a link to the outside just before its deletion is
    ///     never deleted through or instead of the link (refused as changed on Linux and macOS; pinned on Windows, where
    ///     the swap fails and the inspected file is deleted), and that a parent folder swapped for a link just before the
    ///     deletion never makes it delete outside: the name is removed relative to the folder that was verified
    ///     (deterministic race injection).
    /// </summary>
    [Fact]
    public void ScopeRace_DeleteIf_NameOrParentSwappedBeforeDelete_NeverDeletesOutside()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                foreach (var swapParent in new[] { false, true })
                {
                    // Arrange: root/a/f.txt has the same name as outside/f.txt
                    using var tree = new TestTree();
                    tree.Write("a/f.txt");
                    var before = tree.OutsideSnapshot();
                    var primitives = new FaultInjectingPrimitives(platform);
                    using var scope = tree.OpenScope(mode, primitives, fast);
                    Arm(primitives, (PrimitiveOperation.DeleteOpened, "f.txt"), () =>
                    {
                        if (swapParent)
                        {
                            SwapForLink(tree, "a");
                        }
                        else
                        {
                            File.Delete(tree.R("a/f.txt"));
                            tree.FolderLink("a/f.txt", tree.Outside);
                        }
                    });

                    // Act
                    var inspected = scope.TryDeleteIf("a/f.txt", _ => true, out var deleted, out var decision);

                    // Assert: a swapped name is refused unless the inspected file pins it; a swapped parent is deleted in
                    // the folder that was verified
                    var label = $"{name}/{mode}/swapParent={swapParent}: {inspected} {deleted} {decision.Fault}";
                    _output.WriteLine(label);
                    var expectDeleted = swapParent || primitives.OpenedNamesPinned;
                    Assert.Equal(expectDeleted, deleted);
                    Assert.Equal(expectDeleted ? PathFault.None : PathFault.Changed, decision.Fault);
                    Assert.Equal(before, tree.OutsideSnapshot());
                    Assert.True(Directory.Exists(tree.Outside), label);
                    Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a cleaned folder swapped for a link to the outside at each step of a stale-temporary cleanup
    ///     (before the folder is reached, before it is listed, before a name is checked, before the removal) never makes
    ///     it remove an outside file of the same name: it is refused, or it removes the temporary file in the folder that
    ///     was verified (deterministic race injection).
    /// </summary>
    [Fact]
    public void ScopeRace_DeleteStaleTemporaries_FolderSwappedForLinkToOutside_NeverDeletesOutside()
    {
        const string Temporary = ".fs-000000000001.tmp";
        var hooks = new (PrimitiveOperation Operation, string? Argument)[]
        {
            (PrimitiveOperation.KernelResolve, null), (PrimitiveOperation.OpenChild, "a"), (PrimitiveOperation.ListNames, null),
            (PrimitiveOperation.StatChild, Temporary), (PrimitiveOperation.DeleteChild, Temporary),
        };
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                foreach (var hook in hooks)
                {
                    // Arrange: root/a and the outside folder both hold an old temporary file of the same name
                    using var tree = new TestTree();
                    tree.Write("a/" + Temporary);
                    File.SetLastWriteTimeUtc(tree.R("a/" + Temporary), DateTime.UtcNow.AddDays(-1));
                    File.WriteAllText(tree.O(Temporary), TestTree.Secret);
                    File.SetLastWriteTimeUtc(tree.O(Temporary), DateTime.UtcNow.AddDays(-1));
                    var before = tree.OutsideSnapshot();
                    var primitives = new FaultInjectingPrimitives(platform);
                    using var scope = tree.OpenScope(mode, primitives, fast);
                    Arm(primitives, hook, () => SwapForLink(tree, "a"));

                    // Act
                    var outcome = Attempt(() => scope.TryDeleteStaleTemporaries("a", TimeSpan.FromHours(1), out var deleted, out var decision)
                        ? "deleted:" + deleted
                        : "refused:" + decision.Fault);

                    // Assert
                    var label = $"{name}/{mode} at {hook.Operation}({hook.Argument}): {outcome}";
                    _output.WriteLine(label);
                    Assert.Contains(outcome, new[] { "deleted:1", "deleted:0", "refused:OutsideRoots", "refused:LinkRefused" });
                    Assert.Equal(before, tree.OutsideSnapshot());
                    Assert.True(File.Exists(tree.O(Temporary)), label);
                    Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a real attacker swapping a folder with a link to the outside never makes a write land outside, in
    ///     both contained modes and with and without the kernel fast path (real race).
    /// </summary>
    [Fact]
    public void ScopeRace_WriteFile_FolderSwapAttack_NeverWritesOutside()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange
                using var tree = new TestTree();
                using var attacker = RaceHarness.FolderSwapper(tree);
                var before = tree.OutsideSnapshot();
                using var scope = tree.OpenScope(mode, platform, fast);
                var counts = new OutcomeCounts();

                // Act
                attacker.Start();
                for (var i = 0; i < RaceHarness.Iterations; i++)
                {
                    counts.Add(Attempt(() => scope.WriteOutcome("swap/out.txt", "W")));
                }

                attacker.Stop();

                // Assert
                _output.WriteLine($"{name}/{mode}: {counts} {attacker}");
                Assert.Equal(before, tree.OutsideSnapshot());
            }
        }
    }

    /// <summary>
    ///     Validates that a real attacker swapping a folder with a link to the outside never makes an exclusive creation or a
    ///     deletion change the outside, although the folder and the outside hold a file of the same name (real race).
    /// </summary>
    [Fact]
    public void ScopeRace_CreateNewAndDelete_FolderSwapAttack_NeverChangesOutside()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange: swap/f.txt inside and outside/f.txt outside have the same name
                using var tree = new TestTree();
                using var attacker = RaceHarness.FolderSwapper(tree);
                var before = tree.OutsideSnapshot();
                using var scope = tree.OpenScope(mode, platform, fast);
                var counts = new OutcomeCounts();

                // Act: delete swap/f.txt, re-create it exclusively, and repeat
                attacker.Start();
                for (var i = 0; i < RaceHarness.Iterations; i++)
                {
                    counts.Add("delete:" + Attempt(() => scope.TryDelete("swap/f.txt", out var d) ? "done" : "refused:" + d.Fault));
                    counts.Add("create:" + Attempt(() =>
                    {
                        var created = scope.TryCreateNew("swap/f.txt", out var stream, out var d);
                        stream?.Dispose();
                        return created ? "done" : "refused:" + d.Fault;
                    }));
                }

                attacker.Stop();

                // Assert
                _output.WriteLine($"{name}/{mode}: {counts} {attacker}");
                Assert.Equal(before, tree.OutsideSnapshot());
            }
        }
    }

    /// <summary>
    ///     Validates that the destination folder, or the source folder, of a move replaced by a link to the outside just
    ///     before the rename never makes the move land in, or take from, the outside: the rename is made relative to the held
    ///     folders, so the entry lands in the folder that was verified (which was moved away; on Windows the held folder
    ///     cannot be renamed, so the swap fails and the move completes in place), and the outside folder is unchanged
    ///     (deterministic race injection).
    /// </summary>
    [Fact]
    public void ScopeRace_Move_ParentSwappedForLinkBeforeRename_NeverMovesOutside()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                foreach (var swapDestination in new[] { true, false })
                {
                    // Arrange: root/src/f.txt moves to root/dst/landed.txt (or out.txt); outside/f.txt has the source's name
                    using var tree = new TestTree();
                    tree.Write("src/f.txt", "F");
                    tree.Folder("dst");
                    var before = tree.OutsideSnapshot();
                    var primitives = new FaultInjectingPrimitives(platform);
                    using var scope = tree.OpenScope(mode, primitives, fast);
                    Arm(primitives, (PrimitiveOperation.MoveName, null), () => SwapForLink(tree, swapDestination ? "dst" : "src"));

                    // Act
                    var destination = swapDestination ? "dst/landed.txt" : "out.txt";
                    var moved = scope.TryMove("src/f.txt", destination, false, out var decision);

                    // Assert: moved in the folders that were verified, wherever they are named now; nothing outside changed
                    var label = $"{name}/{mode}/swapDestination={swapDestination}: {moved} {decision.Fault}";
                    _output.WriteLine(label);
                    Assert.True(moved, label);
                    Assert.Equal(before, tree.OutsideSnapshot());
                    Assert.Equal("F", File.ReadAllText(Directory.GetFiles(tree.Root, swapDestination ? "landed.txt" : "out.txt", SearchOption.AllDirectories).Single()));
                    Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a destination name taken, or planted as a link, just before the exclusive rename is Exists and is
    ///     never replaced or followed (deterministic race injection). A source or an overwritten destination swapped after
    ///     the decision is the next tests.
    /// </summary>
    [Fact]
    public void ScopeRace_Move_NamesSwappedBeforeRename_ChangedOrExistsNeverFollowedNeverReplaced()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // The destination becomes a file; a link
                var scenarios = new (string Name, Action<TestTree> Swap, PathFault Expected)[]
                {
                    ("destination-file", t => File.WriteAllText(t.R("dst/g.txt"), "TAKEN"), PathFault.Exists),
                    ("destination-link", t => t.FolderLink("dst/g.txt", t.Outside), PathFault.Exists),
                };
                foreach (var (scenario, swap, expected) in scenarios)
                {
                    // Arrange
                    using var tree = new TestTree();
                    tree.Write("src/f.txt", "F");
                    tree.Folder("dst");
                    var before = tree.OutsideSnapshot();
                    var primitives = new FaultInjectingPrimitives(platform);
                    using var scope = tree.OpenScope(mode, primitives, fast);
                    Arm(primitives, (PrimitiveOperation.MoveName, null), () => swap(tree));

                    // Act
                    var moved = scope.TryMove("src/f.txt", "dst/g.txt", false, out var decision);

                    // Assert
                    var label = $"{name}/{mode}/{scenario}: {moved} {decision.Fault}";
                    _output.WriteLine(label);
                    Assert.False(moved, label);
                    Assert.Equal(expected, decision.Fault);
                    Assert.Equal(before, tree.OutsideSnapshot());
                    Assert.True(Directory.Exists(tree.Outside));
                    Assert.True(File.Exists(tree.R("src/f.txt")), label);
                    Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a source name that no longer holds the entry its decision was made on is never moved: swapped for
    ///     a link to the outside, for another file, or given a hard link after the decision, the move is refused as
    ///     <see cref="PathFault.Changed"/> and moves nothing (on Windows the handle that is renamed proves it, on Linux and
    ///     macOS the name is read again immediately before the rename), the swapped entry is still at the source, nothing
    ///     is at the destination, and the outside is untouched (deterministic race injection).
    /// </summary>
    [Fact]
    public void ScopeRace_Move_SourceSwappedAfterDecision_ChangedNothingMoved()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // The original source is kept under another name, so no entry can reuse its identity (ext4 reuses inodes)
                var scenarios = new (string Name, Action<TestTree> Swap, Func<TestTree, bool> Kept)[]
                {
                    ("source-link", t => { File.Move(t.R("src/f.txt"), t.R("src/f.keep")); t.FolderLink("src/f.txt", t.Outside); }, t => new DirectoryInfo(t.R("src/f.txt")).LinkTarget is not null),
                    ("source-other", t => { File.Move(t.R("src/f.txt"), t.R("src/f.keep")); File.WriteAllText(t.R("src/f.txt"), "OTHER"); }, t => File.ReadAllText(t.R("src/f.txt")) == "OTHER"),
                    ("source-gains-hard-link", t => t.HardLink("src/second.txt", t.R("src/f.txt")), t => File.Exists(t.R("src/f.txt")) && File.Exists(t.R("src/second.txt"))),
                };
                foreach (var (scenario, swap, kept) in scenarios)
                {
                    // Arrange
                    using var tree = new TestTree();
                    tree.Write("src/f.txt", "F");
                    tree.Folder("dst");
                    var before = tree.OutsideSnapshot();
                    var primitives = new FaultInjectingPrimitives(platform);
                    using var scope = tree.OpenScope(mode, primitives, fast);
                    Arm(primitives, (PrimitiveOperation.MoveName, null), () => swap(tree));

                    // Act
                    var moved = scope.TryMove("src/f.txt", "dst/g.txt", false, out var decision);

                    // Assert
                    var label = $"{name}/{mode}/{scenario}: {moved} {decision.Fault}";
                    _output.WriteLine(label);
                    Assert.False(moved, label);
                    Assert.Equal(PathFault.Changed, decision.Fault);
                    Assert.True(kept(tree), label);
                    Assert.False(File.Exists(tree.R("dst/g.txt")) || Directory.Exists(tree.R("dst/g.txt")), label);
                    Assert.Equal(before, tree.OutsideSnapshot());
                    Assert.True(Directory.Exists(tree.Outside));
                    Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that an existing destination that the move was decided to replace is never replaced once it no longer
    ///     is that entry: swapped for a link to the outside, for another file, or given a hard link after the decision, the
    ///     move with <c>overwrite</c> is refused as <see cref="PathFault.Changed"/>, the destination keeps what it holds
    ///     now, the source stays, and the outside is untouched (deterministic race injection; the destination is read
    ///     again immediately before the rename on every platform).
    /// </summary>
    [Fact]
    public void ScopeRace_Move_OverwriteDestinationSwapped_ChangedDestinationKept()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                var scenarios = new (string Name, Action<TestTree> Swap, Func<TestTree, bool> Kept)[]
                {
                    ("destination-link", t => { File.Move(t.R("dst/g.txt"), t.R("dst/g.keep")); t.FolderLink("dst/g.txt", t.Outside); }, t => new DirectoryInfo(t.R("dst/g.txt")).LinkTarget is not null),
                    ("destination-other", t => { File.Move(t.R("dst/g.txt"), t.R("dst/g.keep")); File.WriteAllText(t.R("dst/g.txt"), "OTHER"); }, t => File.ReadAllText(t.R("dst/g.txt")) == "OTHER"),
                    ("destination-gains-hard-link", t => t.HardLink("dst/second.txt", t.R("dst/g.txt")), t => File.ReadAllText(t.R("dst/g.txt")) == "OLD" && File.Exists(t.R("dst/second.txt"))),
                };
                foreach (var (scenario, swap, kept) in scenarios)
                {
                    // Arrange: the destination exists and the move asks to replace it
                    using var tree = new TestTree();
                    tree.Write("src/f.txt", "F");
                    tree.Write("dst/g.txt", "OLD");
                    var before = tree.OutsideSnapshot();
                    var primitives = new FaultInjectingPrimitives(platform);
                    using var scope = tree.OpenScope(mode, primitives, fast);
                    Arm(primitives, (PrimitiveOperation.MoveName, null), () => swap(tree));

                    // Act
                    var moved = scope.TryMove("src/f.txt", "dst/g.txt", true, out var decision);

                    // Assert
                    var label = $"{name}/{mode}/{scenario}: {moved} {decision.Fault}";
                    _output.WriteLine(label);
                    Assert.False(moved, label);
                    Assert.Equal(PathFault.Changed, decision.Fault);
                    Assert.True(kept(tree), label);
                    Assert.Equal("F", File.ReadAllText(tree.R("src/f.txt")));
                    Assert.Equal(before, tree.OutsideSnapshot());
                    Assert.True(Directory.Exists(tree.Outside));
                    Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
                }
            }
        }
    }

    /// <summary>
    ///     Validates that a real attacker swapping a folder with a link to the outside never makes a move change the outside,
    ///     although the folder and the outside hold a file of the same name, in both contained modes and with and without the
    ///     kernel fast path (real race).
    /// </summary>
    [Fact]
    public void ScopeRace_Move_FolderSwapAttack_NeverChangesOutside()
    {
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange: swap/f.txt inside and outside/f.txt outside have the same name
                using var tree = new TestTree();
                using var attacker = RaceHarness.FolderSwapper(tree);
                var before = tree.OutsideSnapshot();
                using var scope = tree.OpenScope(mode, platform, fast);
                var counts = new OutcomeCounts();

                // Act: rename swap/f.txt to swap/g.txt and back, and move it out of the folder and back
                attacker.Start();
                for (var i = 0; i < RaceHarness.Iterations; i++)
                {
                    counts.Add("rename:" + Attempt(() => scope.TryMove("swap/f.txt", "swap/g.txt", true, out var d) ? "done" : "refused:" + d.Fault));
                    counts.Add("back:" + Attempt(() => scope.TryMove("swap/g.txt", "swap/f.txt", true, out var d) ? "done" : "refused:" + d.Fault));
                    counts.Add("out:" + Attempt(() => scope.TryMove("swap/f.txt", "moved.txt", true, out var d) ? "done" : "refused:" + d.Fault));
                    counts.Add("in:" + Attempt(() => scope.TryMove("moved.txt", "swap/f.txt", true, out var d) ? "done" : "refused:" + d.Fault));
                }

                attacker.Stop();

                // Assert
                _output.WriteLine($"{name}/{mode}: {counts} {attacker}");
                Assert.Equal(before, tree.OutsideSnapshot());
            }
        }
    }

    /// <summary>
    ///     Validates the re-check right before a folder is created (deny patterns, decision C17): a folder above the held
    ///     parent that is renamed to a denied name after the reach decided it is caught when the real path of the held
    ///     parent is read again, so the creation is Denied and nothing is created in the denied folder (deterministic race
    ///     injection). Skipped on Windows, where a held folder cannot be renamed.
    /// </summary>
    [Fact]
    public void ScopeRace_CreateFolder_AncestorRenamedBeforeCreation_Denied()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a held folder handle prevents renaming it on Windows");
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            // Arrange: plain/ is reached and decided as allowed; just before the creation it becomes vault/, which is denied
            using var tree = new TestTree();
            tree.Folder("plain");
            var primitives = new FaultInjectingPrimitives(platform);
            using var scope = tree.OpenScope(LinkMode.Within, primitives, fast, denyPatterns: ["vault/**"]);
            Arm(primitives, (PrimitiveOperation.StatChild, "fresh"), () => Directory.Move(tree.R("plain"), tree.R("vault")));

            // Act
            var created = scope.TryCreateFolder("plain/fresh", out _, out var decision);

            // Assert
            var label = $"{name}: {created} {decision.Fault}";
            Assert.False(created, label);
            Assert.Equal(PathFault.Denied, decision.Fault);
            Assert.False(Directory.Exists(tree.R("vault/fresh")), label);
            Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
        }
    }

    /// <summary>
    ///     Validates the re-check of both ends of a move (deny patterns, decision C17): a folder above the held source
    ///     folder that is renamed to a denied name after the reach decided it is caught when the real path of the held
    ///     folder is read again, so the move is Denied and nothing is moved (deterministic race injection). Skipped on
    ///     Windows, where a held folder cannot be renamed.
    /// </summary>
    [Fact]
    public void ScopeRace_Move_AncestorRenamedBetweenReachAndSeam_Denied()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a held folder handle prevents renaming it on Windows");
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            // Arrange: plain/f.txt is moved to dst/g.txt; after the walks plain/ becomes vault/, which is denied
            using var tree = new TestTree();
            tree.Write("plain/f.txt", "F");
            tree.Folder("dst");
            var primitives = new FaultInjectingPrimitives(platform);
            using var scope = tree.OpenScope(LinkMode.Within, primitives, fast, denyPatterns: ["vault/**"]);
            Arm(primitives, (PrimitiveOperation.StatChild, "f.txt"), () => Directory.Move(tree.R("plain"), tree.R("vault")));

            // Act
            var moved = scope.TryMove("plain/f.txt", "dst/g.txt", false, out var decision);

            // Assert
            var label = $"{name}: {moved} {decision.Fault}";
            Assert.False(moved, label);
            Assert.Equal(PathFault.Denied, decision.Fault);
            Assert.True(File.Exists(tree.R("vault/f.txt")), label);
            Assert.False(File.Exists(tree.R("dst/g.txt")), label);
            Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
        }
    }

    /// <summary>
    ///     Arms a hook that runs a swap once, before the first matching operation, tolerating a swap that the operating
    ///     system refuses because a held handle pins the entry (Windows).
    /// </summary>
    /// <param name="primitives">The fault-injecting primitives.</param>
    /// <param name="hook">The operation and argument (null matches any) to run before.</param>
    /// <param name="swap">The swap.</param>
    private static void Arm(FaultInjectingPrimitives primitives, (PrimitiveOperation Operation, string? Argument) hook, Action swap)
    {
        var fired = false;
        primitives.Before = (operation, argument) =>
        {
            if (fired || operation != hook.Operation || (hook.Argument is not null && hook.Argument != argument))
            {
                return;
            }

            fired = true;
            try
            {
                swap();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Pinned: the operation completes on the original entry
            }
        };
    }

    /// <summary>
    ///     Arms a hook that runs a swap once, right after the first matching operation, tolerating a swap that the
    ///     operating system refuses because a held handle pins the entry (Windows).
    /// </summary>
    /// <param name="primitives">The fault-injecting primitives.</param>
    /// <param name="hook">The operation and argument (null matches any) to run after.</param>
    /// <param name="swap">The swap.</param>
    private static void ArmAfter(FaultInjectingPrimitives primitives, (PrimitiveOperation Operation, string? Argument) hook, Action swap)
    {
        var fired = false;
        primitives.After = (operation, argument) =>
        {
            if (fired || operation != hook.Operation || (hook.Argument is not null && hook.Argument != argument))
            {
                return;
            }

            fired = true;
            try
            {
                swap();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Pinned: the operation completes on the original entry
            }
        };
    }

    /// <summary>
    ///     Moves a root-relative folder away and puts a folder link to the outside in its place.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="relative">The folder.</param>
    private static void SwapForLink(TestTree tree, string relative)
    {
        Directory.Move(tree.R(relative), tree.R(relative + ".moved"));
        tree.FolderLink(relative, tree.Outside);
    }

    /// <summary>
    ///     Runs one raced operation, reporting an operating-system error (for example a sharing violation with the attacker
    ///     on Windows) as an outcome instead of a failure, since only the outside folder's content is asserted.
    /// </summary>
    /// <param name="operation">The operation.</param>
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
