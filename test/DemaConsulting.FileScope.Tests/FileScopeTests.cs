using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of FileScope: the public path API, and the contained-mode read core (roots, decision, and walk)
///     exercised end to end on the real file system.
/// </summary>
/// <remarks>
///     The contained-mode scenarios drive the internal read core directly until the public Scope type lands; they then
///     move to Scope unchanged in intent.
/// </remarks>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates that a relative path is resolved against the caller's base folder, never the process working
    ///     folder.
    /// </summary>
    [Fact]
    public void FileScope_Resolve_RelativePath_UsesBaseNotWorkingDirectory()
    {
        // Arrange
        using var tree = new TestTree();
        var workingDirectory = Environment.CurrentDirectory;

        // Act
        var resolved = FsPath.Resolve(tree.Root, "sub/../f.txt");

        // Assert
        Assert.Equal(tree.R("f.txt"), resolved);
        Assert.False(resolved.StartsWith(workingDirectory + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        Assert.Equal(workingDirectory, Environment.CurrentDirectory);
    }

    /// <summary>
    ///     Validates the scratch workflow of a tool's self-validation end to end: a scratch workspace is created, written
    ///     through its scope (whole and streamed), checked with the existence helpers and the file identity, and removed on
    ///     disposal even with a folder link inside it, whose target is untouched.
    /// </summary>
    [Fact]
    public void FileScope_ScratchWorkspace_WriteCheckAndDispose_NoTraceAndLinkTargetKept()
    {
        // Arrange
        using var tree = new TestTree();
        var before = tree.OutsideSnapshot();
        string workspace;

        // Act
        using (var scratch = ScratchDirectory.Create("fs-system-"))
        {
            workspace = scratch.Path;
            var scope = scratch.Scope;
            scope.WriteAllText("a/in.txt", "IN");
            scope.Write("a/out.bin", stream => stream.Write("OUT"u8));
            TestTree.CreateFolderLink(scratch.PathOf("a/link"), tree.Outside);
            Assert.True(scratch.TryCreateLink(LinkKind.HardLink, "a/hard.txt", "a/in.txt", out _, out var reason), reason);

            // Assert while the workspace exists
            Assert.True(scope.FileExists("a/in.txt"));
            Assert.False(scope.FileExists("a"));
            Assert.True(scope.FolderExists("a"));
            Assert.True(scope.IsSameFile("a/in.txt", "a/hard.txt"));
            Assert.False(scope.IsSameFile("a/in.txt", "a/out.bin"));
        }

        // Assert: nothing is left and the outside folder is intact
        Assert.False(Directory.Exists(workspace));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates the scratch link workflow end to end for every kind of link: the probe says whether the machine can
    ///     create the kind; when it can, the link is created and resolves to its target, and when it cannot, the reason is
    ///     given and the kind is not one the run requires (a run that requires links fails for a supported kind the
    ///     machine cannot create); a link that would leave the workspace is refused with a PathException.
    /// </summary>
    [Fact]
    public void FileScope_ScratchLinks_AllKinds_CreatedOrUnavailableWithReason()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-system-");
        scratch.WriteText("t/f.txt", "F");
        scratch.CreateFolder("t/d");

        foreach (var kind in Enum.GetValues<LinkKind>())
        {
            var toFile = kind is LinkKind.HardLink or LinkKind.SymbolicLinkFile;
            var target = toFile ? "t/f.txt" : "t/d";

            // Act
            var can = scratch.CanCreateLink(kind, out var probeReason);
            if (!can)
            {
                // Assert: unavailable with a reason, and never required when the system cannot ever create it
                Assert.NotEmpty(probeReason);
                Assert.False(ScratchDirectory.IsLinkRequired(kind), $"{kind} is required but unavailable: {probeReason}");
                continue;
            }

            var created = scratch.TryCreateLink(kind, "links/" + kind, target, out var full, out var reason);

            // Assert
            Assert.True(created, reason);
            Assert.Equal(scratch.PathOf("links/" + kind), full);
            if (kind == LinkKind.HardLink)
            {
                Assert.True(scratch.Scope.IsSameFile("links/HardLink", target));
            }
            else if (toFile)
            {
                Assert.Equal("F", File.ReadAllText(full));
            }
            else
            {
                Assert.True(Directory.Exists(full));
            }
        }

        Assert.Throws<PathException>(() => scratch.TryCreateLink(LinkKind.HardLink, "../escape.txt", "t/f.txt", out _, out _));
    }

    /// <summary>
    ///     Validates the crash-safe log workflow end to end: an existing log is replaced when the log stream is opened
    ///     (visible while writing, without a commit), a failed open keeps the previous log, and a hard link at the log
    ///     name is refused without <c>AllowHardLinks</c> and, with it, replaced as a name, never written through.
    /// </summary>
    [Fact]
    public void FileScope_CreateOrReplace_ExistingLogAndFailedOpen_ReplacedAtOpenOrPreviousKept()
    {
        // Arrange: root/run.log exists, root/linked.log is a second name of outside/secret.txt, root/d is a folder
        using var tree = new TestTree();
        tree.Write("run.log", "PREVIOUS-RUN");
        tree.Write("d/x.txt");
        tree.HardLink("linked.log", tree.O("secret.txt"));
        var before = tree.OutsideSnapshot();
        using var scope = tree.OpenScope(LinkMode.Block, allowHardLinks: true);
        using var strict = tree.OpenScope(LinkMode.Block);

        // Act
        var refused = strict.TryCreateOrReplace("linked.log", out var refusedStream, out var refusedDecision);
        using (var stream = scope.CreateOrReplace("run.log"))
        using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)) { AutoFlush = true })
        {
            writer.Write("NEW-ENTRY");
            Assert.Equal("NEW-ENTRY", ScopeTestExtensions.ReadShared(tree.R("run.log")));
        }

        var failed = scope.TryCreateOrReplace("d", out var failedStream, out var failedDecision);
        using (var linked = scope.CreateOrReplace("linked.log"))
        {
            linked.Write("LOG"u8);
        }

        // Assert
        Assert.False(refused);
        Assert.Null(refusedStream);
        Assert.Equal(PathFault.HardLinkRefused, refusedDecision.Fault);
        Assert.False(failed);
        Assert.Null(failedStream);
        Assert.Equal(PathFault.NotRegularFile, failedDecision.Fault);
        Assert.True(File.Exists(tree.R("d/x.txt")));
        Assert.Equal("LOG", File.ReadAllText(tree.R("linked.log")));
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    ///     Validates that the non-throwing existence checks answer a missing file, a folder, and a file, and report a
    ///     refused path as not answered with the fault, instead of throwing.
    /// </summary>
    [Fact]
    public void FileScope_TryFileExists_RefusedAndMissingPaths_FalseWithDecision()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.pdf");
        tree.Folder("dir");
        using var scope = tree.OpenScope(LinkMode.Block);

        // Act
        var file = scope.TryFileExists("a.pdf", out var fileExists, out _);
        var folder = scope.TryFileExists("dir", out var folderIsFile, out _);
        var missing = scope.TryFileExists("missing.pdf", out var missingExists, out var missingDecision);
        var invalid = scope.TryFileExists("bad\0.pdf", out var invalidExists, out var invalidDecision);
        var outside = scope.TryFileExists("../outside/f.txt", out var outsideExists, out var outsideDecision);

        // Assert
        Assert.True(file && fileExists);
        Assert.True(folder);
        Assert.False(folderIsFile);
        Assert.True(missing);
        Assert.False(missingExists);
        Assert.True(missingDecision.IsAllowed);
        Assert.False(invalid);
        Assert.False(invalidExists);
        Assert.Equal(PathFault.InvalidName, invalidDecision.Fault);
        Assert.False(outside);
        Assert.False(outsideExists);
        Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
    }

    /// <summary>
    ///     Validates that the scratch helpers write bytes and text and create a folder, returning full paths that the
    ///     scope reads back.
    /// </summary>
    [Fact]
    public void FileScope_ScratchHelpers_WriteTextFolder_FullPathsReturned()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-system-");

        // Act
        var text = scratch.WriteText("in/a.txt", "A");
        var bytes = scratch.Write("in/b.bin", [1, 2]);
        var folder = scratch.CreateFolder("out/deep");

        // Assert
        Assert.Equal(scratch.PathOf("in/a.txt"), text);
        Assert.Equal(scratch.PathOf("in/b.bin"), bytes);
        Assert.Equal(scratch.PathOf("out/deep"), folder);
        Assert.Equal("A", scratch.Scope.ReadAllText("in/a.txt"));
        Assert.Equal([1, 2], scratch.Scope.ReadAllBytes("in/b.bin"));
        Assert.True(scratch.Scope.FolderExists("out/deep"));
    }

    /// <summary>
    ///     Validates that a scratch path with a colon in a name, as a page-range name such as "a.pdf:2" is, resolves and
    ///     is written on Linux and macOS and is refused as an alternate stream on Windows (one scenario, each operating
    ///     system with its own expectation).
    /// </summary>
    [Fact]
    public void FileScope_NativePathOf_ColonName_LegalOnUnixRefusedOnWindows()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-system-");

        // Act
        var portable = Assert.Throws<PathException>(() => scratch.PathOf("a.pdf:2"));
        var native = Record.Exception(() => scratch.NativePathOf("a.pdf:2"));

        // Assert
        Assert.Equal(PathFault.InvalidName, portable.Fault);
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(PathFault.AlternateStream, Assert.IsType<PathException>(native).Fault);
        }
        else
        {
            Assert.Null(native);
            Assert.Equal(scratch.NativePathOf("a.pdf:2"), scratch.WriteText("a.pdf:2", "PAGE"));
            Assert.Equal("PAGE", scratch.Scope.ReadAllText("a.pdf:2"));
        }
    }

    /// <summary>
    ///     Validates that joining a rooted later segment is refused with the Rooted fault.
    /// </summary>
    [Fact]
    public void FileScope_Join_RootedLaterSegment_ThrowsRooted()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        var error = Assert.Throws<PathException>(() => FsPath.Join(tree.Root, "sub", tree.Outside));

        // Assert
        Assert.Equal(PathFault.Rooted, error.Fault);
    }

    /// <summary>
    ///     Validates that joining relative segments keeps every segment.
    /// </summary>
    [Fact]
    public void FileScope_Join_RelativeSegments_KeepsAllSegments()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        var joined = FsPath.Join(tree.Root, "a", "b", "c", "d.txt");

        // Assert
        Assert.Equal(tree.R("a/b/c/d.txt"), joined);
    }

    /// <summary>
    ///     Validates that normalization collapses '.', '..', and repeated separators without consulting the file
    ///     system.
    /// </summary>
    [Fact]
    public void FileScope_Normalize_MixedSeparatorsAndDots_ReturnsCanonicalForm()
    {
        // Arrange
        var separator = Path.DirectorySeparatorChar;

        // Act
        var normalized = FsPath.Normalize("a/./b//c/../d");

        // Assert
        Assert.Equal($"a{separator}b{separator}d", normalized);
    }

    /// <summary>
    ///     Validates that an extended-length path's '..' segments are collapsed (Windows).
    /// </summary>
    [Fact]
    public void FileScope_Resolve_ExtendedLengthWithParent_CollapsesParent()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows path forms");

        // Act
        var resolved = FsPath.Resolve(@"C:\base", @"\\?\C:\root\..\outside");

        // Assert
        Assert.Equal(@"C:\outside", resolved);
    }

    /// <summary>
    ///     Validates that a drive-relative path is refused (Windows).
    /// </summary>
    [Fact]
    public void FileScope_Resolve_DriveRelative_ThrowsDriveRelative()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows path forms");

        // Act
        var error = Assert.Throws<PathException>(() => FsPath.Resolve(@"C:\base", "C:foo"));

        // Assert
        Assert.Equal(PathFault.DriveRelative, error.Fault);
    }

    /// <summary>
    ///     Validates that a device-namespace path is refused (Windows).
    /// </summary>
    [Fact]
    public void FileScope_Resolve_DevicePath_ThrowsDeviceNamespace()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows path forms");

        // Act
        var error = Assert.Throws<PathException>(() => FsPath.Resolve(@"C:\base", @"\\.\COM1"));

        // Assert
        Assert.Equal(PathFault.DeviceNamespace, error.Fault);
    }

    /// <summary>
    ///     Validates that a UNC path is classified as a network path (Windows).
    /// </summary>
    [Fact]
    public void FileScope_Classify_UncPath_ReturnsNetwork()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows path forms");

        // Act
        var form = FsPath.Classify(@"\\server\share\f.txt");

        // Assert
        Assert.Equal(PathForm.Network, form);
    }

    /// <summary>
    ///     Validates that case variants are the same path on Windows and macOS.
    /// </summary>
    [Fact]
    public void FileScope_PathIdentity_CaseVariant_EqualOnWindowsAndMac()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "case-insensitive platform rule");

        // Act
        var equal = PathIdentity.Comparer.Equals("/Root/File.TXT", "/root/file.txt");

        // Assert
        Assert.True(equal);
        Assert.Equal(StringComparison.OrdinalIgnoreCase, PathIdentity.Comparison);
    }

    /// <summary>
    ///     Validates that case variants are different paths on Linux.
    /// </summary>
    [Fact]
    public void FileScope_PathIdentity_CaseVariant_DistinctOnLinux()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsLinux(), "case-sensitive platform rule");

        // Act
        var equal = PathIdentity.Comparer.Equals("/Root/File.TXT", "/root/file.txt");

        // Assert
        Assert.False(equal);
        Assert.Equal(StringComparison.Ordinal, PathIdentity.Comparison);
    }

    /// <summary>
    ///     Validates that the on-disk spelling of a wrongly cased path is returned.
    /// </summary>
    [Fact]
    public void FileScope_GetOnDiskCase_WrongCase_ReturnsDiskSpelling()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("Sub/File.txt");

        // Act
        var spelled = FsPath.GetOnDiskCase(tree.R("sub/FILE.TXT"));

        // Assert
        Assert.Equal(tree.R("Sub/File.txt"), spelled);
    }

    /// <summary>
    ///     Validates that a spelling matching two case variants on disk is refused as ambiguous (Linux).
    /// </summary>
    [Fact]
    public void FileScope_GetOnDiskCase_TwoCaseVariants_ThrowsAmbiguous()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsLinux(), "case-sensitive file system");
        using var tree = new TestTree();
        tree.Write("File.txt");
        tree.Write("FILE.txt");

        // Act
        var error = Assert.Throws<PathException>(() => FsPath.GetOnDiskCase(tree.R("file.txt")));

        // Assert
        Assert.Equal(PathFault.Ambiguous, error.Fault);
    }

    /// <summary>
    ///     Validates that a sibling folder sharing the root's name as a prefix is not under the root.
    /// </summary>
    [Fact]
    public void FileScope_IsUnder_SiblingWithSamePrefix_ReturnsFalse()
    {
        // Arrange
        using var tree = new TestTree();

        // Act / Assert
        Assert.False(FsPath.IsUnder(tree.Root, tree.Root + "-sibling"));
        Assert.True(FsPath.IsUnder(tree.Root, tree.R("a/b")));
    }

    /// <summary>
    ///     Validates that resolving an untrusted path that climbs out of the root is refused with the Escapes fault.
    /// </summary>
    [Fact]
    public void FileScope_ResolveUnder_EscapingPath_ThrowsEscapes()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        var error = Assert.Throws<PathException>(() => FsPath.ResolveUnder(tree.Root, "a/../../outside/f.txt"));

        // Assert
        Assert.Equal(PathFault.Escapes, error.Fault);
    }

    /// <summary>
    ///     Validates that a name containing dots ('a..b') is a name, not a parent reference.
    /// </summary>
    [Fact]
    public void FileScope_ResolveUnder_NameWithDots_Accepted()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        var resolved = FsPath.ResolveUnder(tree.Root, "a..b/c");

        // Assert
        Assert.Equal(tree.R("a..b/c"), resolved);
    }

    /// <summary>
    ///     Validates that a reserved device name with an extension is not a portable name.
    /// </summary>
    [Fact]
    public void FileScope_PortableName_ReservedNameWithExtension_Rejected()
    {
        // Act
        var valid = PortableName.IsValid("CON.txt", out var fault);

        // Assert
        Assert.False(valid);
        Assert.Equal(PathFault.ReservedName, fault);
    }

    /// <summary>
    ///     Validates that mapping text to a portable name is deterministic and yields a valid name.
    /// </summary>
    [Fact]
    public void FileScope_PortableName_FromText_MapsDeterministically()
    {
        // Act
        var first = PortableName.From("Report: Q1/Q2 <draft>");
        var second = PortableName.From("Report: Q1/Q2 <draft>");

        // Assert
        Assert.Equal(first, second);
        Assert.True(PortableName.IsValid(first, out _));
    }

    /// <summary>
    ///     Validates that a package segment containing a separator is rejected.
    /// </summary>
    [Fact]
    public void FileScope_PortableName_PackageSegmentWithSeparator_Rejected()
    {
        // Act / Assert
        Assert.False(PortableName.IsSafePackageSegment("a/b"));
        Assert.True(PortableName.IsSafePackageSegment("docs"));
    }

    /// <summary>
    ///     Validates the link modes on a link to the outside: follow reads it, within and block refuse it.
    /// </summary>
    [Fact]
    public void FileScope_LinkModes_LinkToOutside_FollowReadsWithinRefusesBlockRefuses()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("escape", tree.Outside);
        using var follow = tree.OpenScope(LinkMode.Follow);
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);

        // Act / Assert
        Assert.Equal("read:SECRET", follow.Outcome("escape/f.txt"));
        Assert.Equal("refused:OutsideRoots", within.Outcome("escape/f.txt"));
        Assert.Equal("refused:LinkRefused", block.Outcome("escape/f.txt"));
    }

    /// <summary>
    ///     Validates that a contained read of a path outside every root throws OutsideRoots.
    /// </summary>
    [Fact]
    public void FileScope_Contained_PathOutsideRoots_ThrowsOutsideRoots()
    {
        // Arrange
        using var tree = new TestTree();
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var error = Assert.Throws<PathAccessException>(() => block.ReadAllText(tree.O("f.txt")));

        // Assert
        Assert.Equal(PathFault.OutsideRoots, error.Fault);
    }

    /// <summary>
    ///     Validates that renaming an ancestor of a root after the scope was created does not move the boundary: an
    ///     impostor created at the old path is never read.
    /// </summary>
    [Fact]
    public void FileScope_Contained_AncestorOfRootRenamedAfterCreation_BoundaryUnchanged()
    {
        // Arrange: root/anc/inner is the scope root
        using var tree = new TestTree();
        tree.Write("anc/inner/f.txt");
        var inner = tree.R("anc/inner");
        using var scope = Scope.Create(new ScopeOptions { BaseDirectory = inner, LinkMode = LinkMode.Within, Roots = [inner] });

        // Act: move the ancestor away (Windows refuses: the held root pins it) and plant an impostor at the old path
        var moved = TryMove(tree.R("anc"), tree.R("anc-moved"));
        if (moved)
        {
            tree.Write("anc/inner/f.txt", TestTree.Secret);
        }

        var outcome = scope.Outcome("f.txt");

        // Assert: the original root is read or the read is refused; the impostor never is
        Assert.NotEqual("read:" + TestTree.Secret, outcome);
        Assert.Contains(outcome, new[] { "read:INSIDE", "refused:OutsideRoots" });
    }

    /// <summary>
    ///     Validates that a final name swapped for a link to the outside at each point of a contained read is refused
    ///     or reads the original file, never the outside.
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_FinalNameSwappedForLinkAtEachHook_RefusedOrOriginal()
    {
        foreach (var hook in Hooks("f.txt"))
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("f.txt");
                AssertSwapIsSafe(tree, mode, hook, "f.txt", () =>
                {
                    File.Delete(tree.R("f.txt"));
                    tree.FolderLink("f.txt", tree.Outside);
                });
            }
        }
    }

    /// <summary>
    ///     Validates that a parent folder swapped for a link to the outside at each point of a contained read is refused
    ///     or reads the original file, never the outside.
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_ParentSwappedForLinkAtEachHook_RefusedOrOriginal()
    {
        foreach (var hook in Hooks("dir", "f.txt"))
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("dir/f.txt");
                AssertSwapIsSafe(tree, mode, hook, "dir/f.txt", () =>
                {
                    Directory.Move(tree.R("dir"), tree.R("dir.hold"));
                    tree.FolderLink("dir", tree.Outside);
                });
            }
        }
    }

    /// <summary>
    ///     Validates that a contained read never reads outside content while an attacker keeps swapping a folder with a
    ///     link to the outside (real race).
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_ConcurrentDirectorySwap_NeverReadsOutside()
    {
        // Arrange
        using var tree = new TestTree();
        var before = tree.OutsideSnapshot();
        var outcomes = new OutcomeCounts();
        using (var attacker = RaceHarness.FolderSwapper(tree))
        using (var scope = tree.OpenScope(LinkMode.Within))
        {
            // Act
            attacker.Start();
            for (var i = 0; i < RaceHarness.Iterations; i++)
            {
                try
                {
                    outcomes.Add(scope.Outcome("swap/f.txt"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    outcomes.Add("error:" + ex.GetType().Name);
                }
            }

            attacker.Stop();
        }

        // Assert
        Assert.Equal(0, outcomes.Get("read:" + TestTree.Secret));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that a hard link inside the root to an outside file whose inside name is removed at each point of
    ///     a contained read is refused, never read, and that the outside is unchanged.
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_HardLinkNameRemovedAtEachHook_NeverReadsOutside()
    {
        foreach (var hook in Hooks("hl.txt"))
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange
                using var tree = new TestTree();
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                var before = tree.OutsideSnapshot();
                var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
                using var scope = tree.OpenScope(mode, primitives);

                // The hook is armed after the scope is created, so it fires inside the read only
                var fired = false;
                primitives.Before = (operation, argument) =>
                {
                    if (!fired && operation == hook.Operation && (hook.Argument is null || hook.Argument == argument))
                    {
                        fired = true;
                        try
                        {
                            File.Delete(tree.R("hl.txt"));
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            // Pinned: the open handle does not share deletion (Windows)
                        }
                    }
                };

                // Act
                var outcome = scope.Outcome("hl.txt");

                // Assert: every outcome is a refusal; the outside file is never read or changed and no handle leaked
                var label = $"{mode} at {hook.Operation}({hook.Argument}): {outcome}";
                Assert.True(outcome.StartsWith("refused:", StringComparison.Ordinal), label);
                Assert.Equal(before, tree.OutsideSnapshot());
                Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
            }
        }
    }

    /// <summary>
    ///     Validates that a contained read of a file with two hard links throws HardLinkRefused.
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_FileWithTwoLinks_ThrowsHardLinkRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hard.txt", tree.O("secret.txt"));
        using var within = tree.OpenScope(LinkMode.Within);

        // Act
        var error = Assert.Throws<PathAccessException>(() => within.ReadAllText("hard.txt"));

        // Assert
        Assert.Equal(PathFault.HardLinkRefused, error.Fault);
    }

    /// <summary>
    ///     Validates that the metadata and existence of a contained file with two hard links throw HardLinkRefused, so the
    ///     size, times, and link count of a file outside every root are not disclosed through a hard link inside a root.
    /// </summary>
    [Fact]
    public void FileScope_ContainedMetadata_FileWithTwoLinks_ThrowsHardLinkRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hard.txt", tree.O("secret.txt"));
        using var within = tree.OpenScope(LinkMode.Within);

        // Act
        var infoError = Assert.Throws<PathAccessException>(() => within.GetInfo("hard.txt"));
        var existsError = Assert.Throws<PathAccessException>(() => within.Exists("hard.txt"));

        // Assert
        Assert.Equal(PathFault.HardLinkRefused, infoError.Fault);
        Assert.Equal(PathFault.HardLinkRefused, existsError.Fault);
    }

    /// <summary>
    ///     Validates that opening a file with two hard links to rewrite it in place throws HardLinkRefused. In-place
    ///     rewriting has no public operation yet, so the test drives the walk that the scope uses.
    /// </summary>
    [Fact]
    public void FileScope_ContainedRewrite_FileWithTwoLinks_ThrowsHardLinkRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hard.txt", tree.O("secret.txt"));
        using var block = tree.Open(LinkMode.Block);

        // Act
        var error = Assert.Throws<PathAccessException>(() => block.Walker.Open("hard.txt", OpenIntent.WriteFile));

        // Assert
        Assert.Equal(PathFault.HardLinkRefused, error.Fault);
        Assert.Equal("f.txt=SECRET;secret.txt=SECRET", tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that a contained read of an alternate data stream is refused (Windows).
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_AlternateStream_ThrowsAlternateStream()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "alternate data streams");
        using var tree = new TestTree();
        tree.Write("f.txt");
        using var within = tree.OpenScope(LinkMode.Within);

        // Act
        var outcome = within.Outcome("f.txt:hidden");

        // Assert
        Assert.Equal("refused:AlternateStream", outcome);
    }

    /// <summary>
    ///     Validates that a contained read of a folder throws NotRegularFile.
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_Folder_ThrowsNotRegularFile()
    {
        // Arrange
        using var tree = new TestTree();
        Directory.CreateDirectory(tree.R("sub"));
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var error = Assert.Throws<PathAccessException>(() => block.ReadAllText("sub"));

        // Assert
        Assert.Equal(PathFault.NotRegularFile, error.Fault);
    }

    /// <summary>
    ///     Validates that a contained read through a short-name alias is refused (Windows).
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_ShortName_ThrowsShortName()
    {
        // Arrange
        Assert.SkipUnless(OperatingSystem.IsWindows(), "short names");
        using var tree = new TestTree();
        tree.Write("LongFolderName/f.txt");
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var outcome = block.Outcome(@"LONGFO~1\f.txt");

        // Assert
        Assert.Equal("refused:ShortName", outcome);
    }

    /// <summary>
    ///     Validates that a contained read of a named pipe is refused without blocking (Linux and macOS).
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_NamedPipe_ThrowsNotRegularFile()
    {
        // Arrange
        Assert.SkipWhen(OperatingSystem.IsWindows(), "named pipes in the file system are POSIX");
        using var tree = new TestTree();
        LinkFactory.CreateNamedPipe(tree.R("pipe"));
        using var within = tree.OpenScope(LinkMode.Within);

        // Act
        var outcome = within.Outcome("pipe");

        // Assert
        Assert.Equal("refused:NotRegularFile", outcome);
    }

    /// <summary>
    ///     Validates that a contained scope is refused on primitives without race-safe operations.
    /// </summary>
    [Fact]
    public void FileScope_Contained_PrimitivesWithoutRaceSafety_ThrowsUnsupported()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = new ScriptedPrimitives { Capabilities = PrimitiveCapabilities.None };

        // Act
        var error = Assert.Throws<PathException>(() => tree.OpenScope(LinkMode.Block, primitives));

        // Assert
        Assert.Equal(PathFault.Unsupported, error.Fault);
    }

    /// <summary>
    ///     Validates that explicitly accepting reduced guarantees creates the scope and reports no race safety.
    /// </summary>
    [Fact]
    public void FileScope_Contained_AcceptReducedGuarantees_ReportsNoRaceSafety()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new ScriptedPrimitives { Capabilities = PrimitiveCapabilities.None };

        // Act
        using var scope = tree.OpenScope(LinkMode.Within, primitives, acceptReducedGuarantees: true);
        var read = scope.TryReadAllText("f.txt", out var text, out var decision);

        // Assert: the name-based fallback reads, and reports the read as reduced
        Assert.False(scope.HasRaceSafety);
        Assert.True(read);
        Assert.Equal(TestTree.Inside, text);
        Assert.True(decision.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that a contained scope whose root is on a file system not identified as local (unknown, as for
    ///     FUSE, or network) is refused with NetworkRefused as an access refusal, and that explicitly accepting reduced
    ///     guarantees creates the scope, reads through it, and reports no race safety.
    /// </summary>
    [Fact]
    public void FileScope_Contained_RootNotOnLocalFileSystem_ThrowsNetworkRefused()
    {
        // Arrange: the real tree, with every handle reported on an unknown or a network file system
        using var tree = new TestTree();
        tree.Write("f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var unknown = new FaultInjectingPrimitives(platform) { MapLocality = (_, _) => FileSystemLocality.Unknown };
        var network = new FaultInjectingPrimitives(platform) { MapLocality = (_, _) => FileSystemLocality.Network };

        // Act
        var unknownError = Assert.Throws<PathAccessException>(() => tree.OpenScope(LinkMode.Within, unknown));
        var networkError = Assert.Throws<PathAccessException>(() => tree.OpenScope(LinkMode.Block, network));
        using var accepted = tree.OpenScope(LinkMode.Within, unknown, acceptReducedGuarantees: true);
        var outcome = accepted.Outcome("f.txt");

        // Assert
        Assert.Equal(PathFault.NetworkRefused, unknownError.Fault);
        Assert.Equal(PathFault.NetworkRefused, networkError.Fault);
        Assert.IsType<UnauthorizedAccessException>(unknownError, exactMatch: false);
        Assert.Empty(unknown.Leaked(accepted.RootSet.Roots[0].Handle));
        Assert.Empty(network.Leaked());
        Assert.False(accepted.HasRaceSafety);
        Assert.Equal("read:INSIDE", outcome);
    }

    /// <summary>
    ///     Validates that a contained scope whose root is on a file system that supports folder hard links (HFS+, as
    ///     classified by the macOS primitives, which name it unknown) is refused with NetworkRefused in both contained
    ///     modes, because a folder inside the root could be another name of a folder outside every root, and that
    ///     explicitly accepting reduced guarantees creates the scope and marks a read as reduced.
    /// </summary>
    [Fact]
    public void FileScope_Contained_RootOnFileSystemWithFolderHardLinks_ThrowsNetworkRefused()
    {
        // Arrange: the real tree, with every handle reported on HFS+ flagged local (MNT_LOCAL) by the kernel
        using var tree = new TestTree();
        tree.Write("a/f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var hfs = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (_, _) => MacPrimitives.ClassifyFileSystem("hfs", 0x00001000, 0),
        };

        // Act
        var withinError = Assert.Throws<PathAccessException>(() => tree.OpenScope(LinkMode.Within, hfs));
        var blockError = Assert.Throws<PathAccessException>(() => tree.OpenScope(LinkMode.Block, hfs));
        using var accepted = tree.OpenScope(LinkMode.Within, hfs, acceptReducedGuarantees: true);
        var read = accepted.TryReadAllText("a/f.txt", out var text, out var decision);

        // Assert
        Assert.Equal(PathFault.NetworkRefused, withinError.Fault);
        Assert.Equal(PathFault.NetworkRefused, blockError.Fault);
        Assert.IsType<UnauthorizedAccessException>(withinError, exactMatch: false);
        Assert.IsType<UnauthorizedAccessException>(blockError, exactMatch: false);
        Assert.Empty(hfs.Leaked(accepted.RootSet.Roots[0].Handle));
        Assert.False(accepted.HasRaceSafety);
        Assert.True(read);
        Assert.Equal(TestTree.Inside, text);
        Assert.True(decision.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates on a real HFS+ disk image attached with hdiutil, mounted inside an APFS root, that HFS+ is refused
    ///     with NetworkRefused (never MountCrossing) by a contained walk that reaches it and by the creation of a
    ///     contained scope rooted on it, in both contained modes; that with reduced guarantees accepted a scope rooted
    ///     on it reports no race safety and marks its reads reduced; and that a folder hard link to a folder outside the
    ///     HFS+ root, planted on the journaled image and asserted to be created, has every allowed operation through it
    ///     marked reduced (macOS only; skips when hdiutil cannot create or attach the image).
    /// </summary>
    [Fact]
    public void FileScope_Contained_RealHfsPlusVolume_RefusedOrMarked()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange: root/vol is a journaled HFS+ volume holding vol/root and vol/outside/secret, with vol/root/alias a
        // folder hard link to vol/outside/secret (asserted created last, so the refusal evidence is always evaluated)
        using var tree = new TestTree();
        using var image = HfsPlusImage.TryAttach(tree.O("image"), tree.R("vol"), out var reason);
        Assert.SkipWhen(image is null, $"hdiutil could not attach an HFS+ image: {reason}");
        Directory.CreateDirectory(tree.R("vol/outside/secret"));
        File.WriteAllText(tree.R("vol/outside/secret/key.txt"), TestTree.Secret);
        Directory.CreateDirectory(tree.R("vol/root"));
        File.WriteAllText(tree.R("vol/root/f.txt"), TestTree.Inside);
        var aliased = LinkFactory.TryCreateFolderHardLink(tree.R("vol/root/alias"), tree.R("vol/outside/secret"), out var error);
        TestContext.Current.TestOutputHelper?.WriteLine($"folder hard link created: {aliased} (errno {error})");
        var hfsRoot = tree.R("vol/root");

        // Act: a walk from the APFS root into the HFS+ volume
        using var apfsScope = tree.OpenScope(LinkMode.Within);
        apfsScope.TryReadAllText("vol/root/f.txt", out _, out var walked);

        // Act: contained scopes rooted on the HFS+ volume
        var errors = new[] { LinkMode.Within, LinkMode.Block }
            .Select(mode => Record.Exception(() => Scope.Create(new ScopeOptions { BaseDirectory = hfsRoot, LinkMode = mode, Roots = [hfsRoot] })))
            .ToList();
        using var accepted = Scope.Create(new ScopeOptions
        {
            BaseDirectory = hfsRoot,
            LinkMode = LinkMode.Within,
            Roots = [hfsRoot],
            AcceptReducedGuarantees = true,
        });
        accepted.TryReadAllText("f.txt", out var text, out var local);
        accepted.TryReadAllText("alias/key.txt", out _, out var throughAlias);
        accepted.TryList("alias", out _, out var listedAlias);
        var glob = accepted.Glob(PatternList.Of("**/*.txt"));

        // Assert
        Assert.Equal(PathFault.NetworkRefused, walked.Fault);
        Assert.All(errors, error => Assert.Equal(PathFault.NetworkRefused, Assert.IsType<PathAccessException>(error).Fault));
        Assert.False(accepted.HasRaceSafety);
        Assert.True(local.IsAllowed);
        Assert.True(local.ReducedGuarantees);
        Assert.Equal(TestTree.Inside, text);
        Assert.True(!throughAlias.IsAllowed || throughAlias.ReducedGuarantees);
        Assert.True(!listedAlias.IsAllowed || listedAlias.ReducedGuarantees);
        Assert.True(glob.Matches.Count == 0 || glob.ReducedGuarantees);
        Assert.True(aliased, $"journaled HFS+ refused the folder hard link: errno {error}");
    }

    /// <summary>
    ///     Validates that a read through a file system that is not identified as local, mounted inside a local root, is
    ///     refused without the opt-in and, with reduced guarantees accepted, is allowed only with the reduced marker,
    ///     while the scope keeps reporting race safety and a read on the local file system is not marked.
    /// </summary>
    [Fact]
    public void FileScope_Contained_MountNotLocalUnderLocalRoot_ReportsReducedGuarantees()
    {
        // Arrange: root/mnt and everything below it is on an unknown file system, as when FUSE is mounted there
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        tree.Write("f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) =>
                real is not null && (string.Equals(real, mnt, StringComparison.OrdinalIgnoreCase) ||
                                     real.StartsWith(mnt + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    ? FileSystemLocality.Unknown
                    : locality,
        };
        using var refusing = tree.OpenScope(LinkMode.Within, primitives);
        using var accepting = tree.OpenScope(LinkMode.Within, primitives, acceptReducedGuarantees: true);

        // Act
        refusing.TryReadAllText("mnt/f.txt", out _, out var refused);
        accepting.TryOpenRead("mnt/f.txt", out var crossedFile, out var crossed);
        accepting.TryReadAllText("f.txt", out _, out var local);
        using (crossedFile)
        {
            // Assert
            Assert.Equal(PathFault.NetworkRefused, refused.Fault);
            Assert.True(crossed.IsAllowed);
            Assert.True(crossed.ReducedGuarantees);
            Assert.True(crossedFile?.ReducedGuarantees);
            Assert.True(local.IsAllowed);
            Assert.False(local.ReducedGuarantees);
            Assert.True(accepting.HasRaceSafety);
        }
    }

    /// <summary>
    ///     Validates that a contained read of a file below a folder on another local mount inside a root (as a bind mount
    ///     of an outside folder), and of a single file on another mount, is refused with MountCrossing in both contained
    ///     modes even with reduced guarantees accepted, while a trusted scope reads it and a read on the root's mount is
    ///     allowed.
    /// </summary>
    [Fact]
    public void FileScope_ContainedRead_FileOnAnotherMount_RefusedMountCrossing()
    {
        // Arrange: root/bind is another mount, as is the single file root/single.txt
        using var tree = new TestTree();
        tree.Write("bind/secret.txt");
        tree.Write("single.txt");
        tree.Write("f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var bind = FaultInjectingPrimitives.OtherMountAt(tree.R("bind"));
        var single = FaultInjectingPrimitives.OtherMountAt(tree.R("single.txt"));
        var primitives = new FaultInjectingPrimitives(platform) { MapMountId = (real, mount) => single(real, bind(real, mount)) };
        var faults = new List<string>();

        // Act
        foreach (var (mode, accept) in new[] { (LinkMode.Within, false), (LinkMode.Block, false), (LinkMode.Within, true), (LinkMode.Block, true) })
        {
            using var scope = tree.OpenScope(mode, primitives, acceptReducedGuarantees: accept);
            scope.TryReadAllText("bind/secret.txt", out _, out var throughFolder);
            scope.TryReadAllText("single.txt", out _, out var singleFile);
            var thrown = Assert.Throws<PathAccessException>(() => scope.ReadAllText("bind/secret.txt"));
            faults.Add($"{throughFolder.Fault}/{singleFile.Fault}/{thrown.Fault}/{scope.ReadAllText("f.txt")}");
        }

        using var trusted = tree.OpenScope(LinkMode.Follow, primitives);

        // Assert
        Assert.All(faults, fault => Assert.Equal("MountCrossing/MountCrossing/MountCrossing/INSIDE", fault));
        Assert.Equal("INSIDE", trusted.ReadAllText("bind/secret.txt"));
    }

    /// <summary>
    ///     Validates that a contained write, creation, or deletion below a folder on another local mount inside a root is
    ///     refused with MountCrossing and changes nothing there, in both contained modes and with reduced guarantees
    ///     accepted.
    /// </summary>
    [Fact]
    public void FileScope_ContainedWrite_FolderOnAnotherMount_RefusedNothingChanged()
    {
        foreach (var (mode, accept) in new[] { (LinkMode.Within, false), (LinkMode.Block, false), (LinkMode.Within, true), (LinkMode.Block, true) })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("bind/f.txt", "OLD");
            var platform = FileSystemPrimitives.ForCurrentPlatform();
            Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
            var primitives = new FaultInjectingPrimitives(platform) { MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("bind")) };
            using var scope = tree.OpenScope(mode, primitives, acceptReducedGuarantees: accept);

            // Act
            var write = Assert.Throws<PathAccessException>(() => scope.WriteAllText("bind/f.txt", "NEW"));
            var create = Assert.Throws<PathAccessException>(() => scope.WriteAllText("bind/sub/new.txt", "NEW"));
            var delete = Assert.Throws<PathAccessException>(() => scope.Delete("bind/f.txt"));

            // Assert
            var label = $"{mode}/accept={accept}";
            Assert.Equal(PathFault.MountCrossing, write.Fault);
            Assert.Equal(PathFault.MountCrossing, create.Fault);
            Assert.Equal(PathFault.MountCrossing, delete.Fault);
            Assert.Equal("OLD", File.ReadAllText(tree.R("bind/f.txt")));
            Assert.False(Directory.Exists(tree.R("bind/sub")), label);
        }
    }

    /// <summary>
    ///     Validates that a tree deletion of a folder whose mount cannot be told (a mount query that fails) is refused with
    ///     MountCrossing and deletes nothing, because the folder is not proved to be on the mount of the folder that holds
    ///     it (fail closed), while the same deletion of a folder whose mount is known works.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_UnknownMountId_RefusedMountCrossingNothingDeleted()
    {
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        Assert.SkipWhen((platform.Capabilities & PrimitiveCapabilities.HandleMount) == 0, "the platform reports no mounts");

        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: the mount of root/unknown cannot be told, that of root/known can
            using var tree = new TestTree();
            tree.Write("unknown/a/f.txt", "F");
            tree.Write("known/a/f.txt", "F");
            var unknown = tree.R("unknown");
            var primitives = new FaultInjectingPrimitives(platform)
            {
                MapMountId = (real, mount) => string.Equals(real, unknown, StringComparison.OrdinalIgnoreCase) ? null : mount,
            };
            using var scope = tree.OpenScope(mode, primitives);

            // Act
            var refused = scope.TryDeleteTree("unknown", out var decision);
            var works = scope.TryDeleteTree("known", out var knownDecision);

            // Assert
            var label = mode.ToString();
            Assert.False(refused, label);
            Assert.Equal(PathFault.MountCrossing, decision.Fault);
            Assert.True(File.Exists(tree.R("unknown/a/f.txt")), label);
            Assert.True(works, knownDecision.Message);
            Assert.False(Directory.Exists(tree.R("known")), label);
        }
    }

    /// <summary>
    ///     Validates that a folder on another local mount inside a root is used when the caller adds the mounted folder as
    ///     a root of its own, named outside the other root (a bind mount makes it one file-system object with the name
    ///     inside the root): reads, listings, writes, and globs below it are allowed in both contained modes. A root that
    ///     the file system finds inside the other root is opened through it and is never on another mount.
    /// </summary>
    [Fact]
    public void FileScope_Contained_MountAddedAsRoot_Allowed()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: root/bind is another mount, the same file-system object as the folder base/mounted, a root of its own
            using var tree = new TestTree();
            tree.Write("bind/f.txt");
            var mounted = Path.Join(tree.Base, "mounted");
            Directory.CreateDirectory(mounted);
            var platform = FileSystemPrimitives.ForCurrentPlatform();
            Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
            var primitives = new FaultInjectingPrimitives(platform)
            {
                MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("bind")),
                MapIdentity = FaultInjectingPrimitives.OneObject(tree.R("bind"), mounted),
            };
            var options = new ScopeOptions { BaseDirectory = tree.Root, LinkMode = mode, Roots = [tree.Root, mounted] };
            using var scope = Scope.Create(options, primitives, useKernelFastPath: false);

            // Act
            var text = scope.ReadAllText("bind/f.txt");
            var listing = scope.List("bind");
            scope.WriteAllText("bind/w.txt", "W");
            var glob = scope.Glob(PatternList.Of("**/*.txt"));

            // Assert
            Assert.Equal("INSIDE", text);
            Assert.Contains(listing, entry => entry.Name == "f.txt");
            Assert.Equal("W", File.ReadAllText(tree.R("bind/w.txt")));
            Assert.Equal(["bind/f.txt", "bind/w.txt"], glob.Matches.Select(m => m.RelativePath));
            Assert.DoesNotContain(glob.Diagnostics, d => d.Fault == PathFault.MountCrossing);
        }
    }

    /// <summary>
    ///     Validates on a real mount that a local file system mounted directly below a local folder (Linux: for example
    ///     '/run' below '/'; macOS: a volume below '/System/Volumes') is refused with MountCrossing by a path operation and
    ///     reported as a Refused diagnostic by a glob, in both contained modes and with reduced guarantees accepted.
    /// </summary>
    [Fact]
    public void FileScope_Contained_LocalMountUnderLocalRoot_RefusedMountCrossing()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "Linux and macOS only");

        // Arrange
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        var mount = RealMounts.FindLocalMountBelowLocalFolder(platform);
        Assert.SkipWhen(mount is null, "no local mount directly below a local folder");
        var (parent, name) = mount!.Value;
        var failures = new List<string>();

        // Act
        foreach (var (mode, accept) in new[] { (LinkMode.Within, false), (LinkMode.Block, false), (LinkMode.Within, true), (LinkMode.Block, true) })
        {
            using var scope = Scope.Create(new ScopeOptions { BaseDirectory = parent, LinkMode = mode, Roots = [parent], AcceptReducedGuarantees = accept });
            scope.TryList(name, out _, out var listed);
            var glob = scope.Glob(PatternList.Of(name + "/*"));
            var refused = glob.Diagnostics.Any(d => d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.MountCrossing);
            if (listed.Fault != PathFault.MountCrossing || glob.Matches.Count > 0 || !refused)
            {
                failures.Add($"{mode}/accept={accept}: list={listed.Fault} matches={glob.Matches.Count} refused={refused}");
            }
        }

        // Assert
        TestContext.Current.TestOutputHelper?.WriteLine($"mount: {parent} / {name}");
        Assert.True(failures.Count == 0, $"'{parent}' / '{name}' expected MountCrossing but: {string.Join("; ", failures)}");
    }

    /// <summary>
    ///     Validates on a real mount that a read of procfs, mounted inside the local root folder '/', is refused without
    ///     the opt-in and, with reduced guarantees accepted, is allowed only with the reduced marker while the scope
    ///     reports race safety (Linux only).
    /// </summary>
    [Fact]
    public void FileScope_Contained_ProcMountedUnderLocalRoot_ReadMarkedReduced()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");
        AssertRealMountMarked("proc/version", scope => scope.TryOpenRead("proc/version", out var file, out var decision)
            ? (decision, ReducedAndDispose(file))
            : (decision, false));
    }

    /// <summary>
    ///     Validates on a real mount that a contained listing of the local root folder '/' whose folder records no entry
    ///     types, so that classifying procfs at '/proc' reaches another file system, is refused with NetworkRefused
    ///     without the opt-in and, with reduced guarantees accepted, is allowed only marked reduced (Linux only).
    /// </summary>
    [Fact]
    public void FileScope_ContainedList_UnknownEntryTypesProcUnderRoot_RefusedOrMarked()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");
        AssertUnknownEntryTypesListingMarked(new LinuxPrimitives { IgnoreEntryTypes = true });
    }

    /// <summary>
    ///     Validates on a real mount that a contained listing of the local root folder '/' whose folder records no entry
    ///     types, so that classifying devfs at '/dev' reaches another file system, is refused with NetworkRefused without
    ///     the opt-in and, with reduced guarantees accepted, is allowed only marked reduced (macOS only).
    /// </summary>
    [Fact]
    public void FileScope_ContainedList_UnknownEntryTypesDevUnderRoot_RefusedOrMarked()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");
        AssertUnknownEntryTypesListingMarked(new MacPrimitives { IgnoreEntryTypes = true });
    }

    /// <summary>
    ///     Validates on a real mount that the metadata of an entry on devfs, mounted inside the local root folder '/', is
    ///     refused without the opt-in and, with reduced guarantees accepted, is reported only with the reduced marker
    ///     (macOS only).
    /// </summary>
    [Fact]
    public void FileScope_Contained_DevMountedUnderLocalRoot_InfoMarkedReduced()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");
        AssertRealMountMarked("dev/null", scope => scope.TryGetInfo("dev/null", out var info, out var decision)
            ? (decision, info.ReducedGuarantees)
            : (decision, false));
    }

    /// <summary>
    ///     Validates that with reduced guarantees accepted, in a scope that reports race safety, every throwing form whose
    ///     result cannot report a reduced guarantee refuses an operation through a file system that is not identified as
    ///     local, mounted inside a local root, with NetworkRefused and changes nothing, while the Try forms perform it and
    ///     mark it reduced.
    /// </summary>
    [Fact]
    public void FileScope_Contained_MountNotLocalUnderLocalRoot_PlainFormsRefusedNothingChanged()
    {
        // Arrange: root/mnt and everything below it is on an unknown file system, as when FUSE is mounted there
        using var tree = new TestTree();
        tree.Write("mnt/f.txt", "OLD");
        tree.Write("mnt/del.txt", "DEL");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) =>
                real is not null && (string.Equals(real, mnt, StringComparison.OrdinalIgnoreCase) ||
                                     real.StartsWith(mnt + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    ? FileSystemLocality.Unknown
                    : locality,
        };
        using var scope = tree.OpenScope(LinkMode.Within, primitives, acceptReducedGuarantees: true);
        string Snapshot() => string.Join(
            ";",
            Directory.GetFileSystemEntries(mnt).Order(StringComparer.Ordinal).Select(entry => Path.GetFileName(entry) + "=" + File.ReadAllText(entry)));
        var before = Snapshot();

        // Act
        var errors = new[]
        {
            Record.Exception(() => scope.ReadAllText("mnt/f.txt")),
            Record.Exception(() => scope.WriteAllText("mnt/f.txt", "NEW")),
            Record.Exception(() => scope.CreateNew("mnt/n.txt").Dispose()),
            Record.Exception(() => scope.Delete("mnt/del.txt")),
            Record.Exception(() => scope.Exists("mnt/f.txt")),
        };
        var after = Snapshot();
        scope.TryReadAllText("mnt/f.txt", out var text, out var read);
        scope.TryWriteAllText("mnt/f.txt", "NEW", out var write);

        // Assert
        Assert.True(scope.HasRaceSafety);
        Assert.All(errors, error => Assert.Equal(PathFault.NetworkRefused, Assert.IsType<PathAccessException>(error).Fault));
        Assert.Equal(before, after);
        Assert.Equal("OLD", text);
        Assert.True(read.ReducedGuarantees);
        Assert.True(write.ReducedGuarantees);
        Assert.Equal("NEW", File.ReadAllText(tree.R("mnt/f.txt")));
    }

    /// <summary>
    ///     Validates that with reduced guarantees accepted for a root that is not on a known local file system the scope
    ///     reports no race safety, and the throwing forms whose result cannot report a reduced guarantee proceed, because
    ///     the scope's report covers them.
    /// </summary>
    [Fact]
    public void FileScope_Contained_RootNotLocalAccepted_PlainFormsProceed()
    {
        // Arrange: every handle is reported on an unknown file system
        using var tree = new TestTree();
        tree.Write("f.txt", "OLD");
        tree.Write("del.txt", "DEL");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform) { MapLocality = (_, _) => FileSystemLocality.Unknown };
        using var scope = tree.OpenScope(LinkMode.Within, primitives, acceptReducedGuarantees: true);

        // Act
        var text = scope.ReadAllText("f.txt");
        scope.WriteAllText("out/w.txt", "NEW");
        scope.Delete("del.txt");
        var exists = scope.Exists("out/w.txt");

        // Assert
        Assert.False(scope.HasRaceSafety);
        Assert.Equal("OLD", text);
        Assert.Equal("NEW", File.ReadAllText(tree.R("out/w.txt")));
        Assert.False(File.Exists(tree.R("del.txt")));
        Assert.True(exists);
    }

    /// <summary>
    ///     Validates on a real mount that ReadAllText of a procfs file, mounted inside the local root folder '/', is
    ///     refused with NetworkRefused in a scope that accepted reduced guarantees and reports race safety, while
    ///     TryReadAllText reads it and marks it reduced (Linux only).
    /// </summary>
    [Fact]
    public void FileScope_Contained_ProcMountedUnderLocalRoot_ReadAllTextRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");
        AssertRealMountPlainRefused(
            scope => scope.ReadAllText("proc/version"),
            scope =>
            {
                scope.TryReadAllText("proc/version", out _, out var decision);
                return decision;
            });
    }

    /// <summary>
    ///     Validates on a real mount that Exists for an entry on devfs, mounted inside the local root folder '/', is
    ///     refused with NetworkRefused in a scope that accepted reduced guarantees and reports race safety, while
    ///     TryGetInfo reports it marked reduced (macOS only).
    /// </summary>
    [Fact]
    public void FileScope_Contained_DevMountedUnderLocalRoot_ExistsRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");
        AssertRealMountPlainRefused(
            scope => scope.Exists("dev/null"),
            scope =>
            {
                scope.TryGetInfo("dev/null", out _, out var decision);
                return decision;
            });
    }

    /// <summary>
    ///     Validates the trusted default: a scope created from a base folder alone follows links, enforces no roots, and
    ///     reads and writes through a link to the outside, as a tool does today.
    /// </summary>
    [Fact]
    public void FileScope_TrustedDefault_BaseOnly_FollowsLinksWithoutRoots()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("escape", tree.Outside);

        // Act
        using var scope = Scope.Trusted(tree.Root);
        var read = scope.ReadAllText("escape/f.txt");
        scope.WriteAllText("escape/new.txt", "NEW");

        // Assert
        Assert.Equal(LinkMode.Follow, scope.LinkMode);
        Assert.False(scope.IsContained);
        Assert.Empty(scope.Roots);
        Assert.Equal(TestTree.Secret, read);
        Assert.Equal("NEW", File.ReadAllText(tree.O("new.txt")));
    }

    /// <summary>
    ///     Validates that contained writes, exclusive creations, and deletions through a folder link to the outside are
    ///     refused in both contained modes and change nothing outside.
    /// </summary>
    [Fact]
    public void FileScope_ContainedWrite_FolderLinkToOutside_RefusedNothingChanged()
    {
        foreach (var (mode, fault) in new[] { (LinkMode.Within, PathFault.OutsideRoots), (LinkMode.Block, PathFault.LinkRefused) })
        {
            // Arrange
            using var tree = new TestTree();
            tree.FolderLink("escape", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var scope = tree.OpenScope(mode);

            // Act
            var write = scope.WriteOutcome("escape/f.txt", "X");
            scope.TryCreateNew("escape/new.txt", out var stream, out var create);
            stream?.Dispose();
            scope.TryDelete("escape/f.txt", out var delete);

            // Assert
            Assert.Equal("refused:" + fault, write);
            Assert.Equal(fault, create.Fault);
            Assert.Equal(fault, delete.Fault);
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates that contained writes, exclusive creations, and deletions never change the outside while an
    ///     attacker keeps swapping their folder with a link to the outside that holds a file of the same name (real race).
    /// </summary>
    [Fact]
    public void FileScope_ContainedWrite_ConcurrentDirectorySwap_NeverChangesOutside()
    {
        // Arrange: swap/f.txt inside and outside/f.txt outside have the same name
        using var tree = new TestTree();
        var before = tree.OutsideSnapshot();
        var outcomes = new OutcomeCounts();
        using (var attacker = RaceHarness.FolderSwapper(tree))
        using (var scope = tree.OpenScope(LinkMode.Within))
        {
            // Act
            attacker.Start();
            for (var i = 0; i < RaceHarness.Iterations; i++)
            {
                outcomes.Add(Attempt(() => scope.WriteOutcome("swap/f.txt", "W")));
                outcomes.Add(Attempt(() => scope.TryDelete("swap/f.txt", out var d) ? "deleted" : "refused:" + d.Fault));
                outcomes.Add(Attempt(() =>
                {
                    var created = scope.TryCreateNew("swap/f.txt", out var stream, out var d);
                    stream?.Dispose();
                    return created ? "created" : "refused:" + d.Fault;
                }));
            }

            attacker.Stop();
        }

        // Assert
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates atomic outputs in every link mode: missing parent folders are created, an existing file is replaced
    ///     whole, no temporary file is left behind, and a hard link to the outside at the destination is never written
    ///     through: its name is replaced in the follow mode and, with hard links allowed, in the contained modes, and
    ///     refused with HardLinkRefused in the contained modes otherwise.
    /// </summary>
    [Fact]
    public void FileScope_WriteFile_ExistingAndHardLinked_ReplacedOrRefusedNeverWrittenThrough()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var allow in new[] { false, true })
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("existing.txt", "A LONGER OLD CONTENT");
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                var before = tree.OutsideSnapshot();
                using var scope = tree.OpenScope(mode, allowHardLinks: allow);

                // Act
                scope.WriteAllText("new/deeper/f.txt", "NEW");
                scope.WriteAllText("existing.txt", "SHORT");
                var replaced = scope.TryWriteFile("hl.txt", "REPLACED"u8, out var decision);

                // Assert
                Assert.Equal("NEW", File.ReadAllText(tree.R("new/deeper/f.txt")));
                Assert.Equal("SHORT", File.ReadAllText(tree.R("existing.txt")));
                Assert.Equal(before, tree.OutsideSnapshot());
                Assert.Empty(Directory.GetFiles(tree.Root, "*.tmp", SearchOption.AllDirectories));
                if (mode == LinkMode.Follow || allow)
                {
                    Assert.True(replaced, $"{mode}/allow={allow}");
                    Assert.Equal("REPLACED", File.ReadAllText(tree.R("hl.txt")));
                    Assert.Equal(1, scope.GetInfo("hl.txt").LinkCount);
                }
                else
                {
                    Assert.False(replaced);
                    Assert.Equal(PathFault.HardLinkRefused, decision.Fault);
                    Assert.Equal(TestTree.Secret, File.ReadAllText(tree.R("hl.txt")));
                }
            }
        }
    }

    /// <summary>
    ///     Validates atomic outputs on the name-based fallback: the trusted scope on it (what <c>Scope.Trusted</c> builds
    ///     where no native primitives exist) and a contained scope switched to it by its opt-in write new and existing
    ///     outputs without reporting them as changed, the contained write is reported reduced, and no temporary file is
    ///     left behind.
    /// </summary>
    [Fact]
    public void FileScope_WriteFile_NameBasedFallback_WrittenNotReportedChanged()
    {
        // Arrange: a trusted scope on the fallback, and a contained scope that Scope.Create switches to it
        using var trustedTree = new TestTree();
        using var containedTree = new TestTree();
        trustedTree.Write("existing.txt", "A LONGER OLD CONTENT");
        containedTree.Write("existing.txt", "A LONGER OLD CONTENT");
        using var trusted = Scope.Create(new ScopeOptions { BaseDirectory = trustedTree.Root }, ManagedPrimitives.Instance);
        using var contained = containedTree.OpenScope(
            LinkMode.Within,
            new ScriptedPrimitives { Capabilities = PrimitiveCapabilities.None },
            acceptReducedGuarantees: true);

        // Act
        trusted.WriteAllText("new/deeper/f.txt", "NEW");
        trusted.WriteAllText("existing.txt", "SHORT");
        contained.WriteAllText("new/deeper/f.txt", "NEW");
        contained.WriteAllText("existing.txt", "SHORT");
        var written = contained.TryWriteAllText("try.txt", "TRY", out var decision);

        // Assert
        foreach (var tree in new[] { trustedTree, containedTree })
        {
            Assert.Equal("NEW", File.ReadAllText(tree.R("new/deeper/f.txt")));
            Assert.Equal("SHORT", File.ReadAllText(tree.R("existing.txt")));
            Assert.Empty(Directory.GetFiles(tree.Root, "*.tmp", SearchOption.AllDirectories));
        }

        Assert.True(written);
        Assert.True(decision.IsAllowed);
        Assert.True(decision.ReducedGuarantees);
        Assert.Equal("TRY", File.ReadAllText(containedTree.R("try.txt")));
    }

    /// <summary>
    ///     Validates exclusive creation: a new file is created and written, and an existing name is refused with Exists
    ///     and left unchanged, in every link mode.
    /// </summary>
    [Fact]
    public void FileScope_CreateNew_NewAndExistingName_CreatedOrExists()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("taken.txt", "KEEP");
            using var scope = tree.OpenScope(mode);

            // Act
            using (var stream = scope.CreateNew("fresh.txt"))
            {
                stream.Write("NEW"u8);
            }

            var error = Assert.Throws<PathException>(() => scope.CreateNew("taken.txt"));

            // Assert
            Assert.Equal("NEW", File.ReadAllText(tree.R("fresh.txt")));
            Assert.Equal(PathFault.Exists, error.Fault);
            Assert.Equal("KEEP", File.ReadAllText(tree.R("taken.txt")));
        }
    }

    /// <summary>
    ///     Validates deletion of one entry: a file is deleted in every link mode, and a folder link to the outside is
    ///     removed itself while its target and the outside are kept in the within and follow modes, but refused with
    ///     LinkRefused, naming it and keeping it, in the block mode, which never touches a link.
    /// </summary>
    [Fact]
    public void FileScope_Delete_FileAndLinkToOutside_LinkRemovedOnlyWhereTheModeAllowsLinks()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt");
            tree.FolderLink("escape", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var scope = tree.OpenScope(mode);

            // Act
            scope.Delete("f.txt");
            var removed = scope.TryDelete("escape", out var decision);

            // Assert
            Assert.False(File.Exists(tree.R("f.txt")), mode.ToString());
            Assert.Equal(mode != LinkMode.Block, removed);
            Assert.Equal(mode != LinkMode.Block, !Directory.Exists(tree.R("escape")));
            if (mode == LinkMode.Block)
            {
                Assert.Equal(PathFault.LinkRefused, decision.Fault);
                Assert.Equal("escape", decision.LinkPath);
            }

            Assert.True(Directory.Exists(tree.Outside));
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates the safe non-recursive deletion of an empty folder through the public API in every link mode: an
    ///     empty folder is removed, a folder with an entry is refused with NotEmpty and kept, and a link to an empty
    ///     outside folder is refused with LinkRefused and neither removed nor followed.
    /// </summary>
    [Fact]
    public void FileScope_DeleteEmptyFolder_EmptyNonEmptyAndLink_OnlyEmptyFolderRemoved()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Folder("out/empty");
            tree.Write("out/full/report.txt");
            Directory.CreateDirectory(tree.O("empty"));
            tree.FolderLink("out/escape", tree.O("empty"));
            var before = tree.OutsideSnapshot();
            using var scope = tree.OpenScope(mode);

            // Act
            scope.DeleteEmptyFolder("out/empty");
            var full = Assert.Throws<PathAccessException>(() => scope.DeleteEmptyFolder("out/full"));
            var escaped = scope.TryDeleteEmptyFolder("out/escape", out var decision);

            // Assert
            Assert.False(Directory.Exists(tree.R("out/empty")), mode.ToString());
            Assert.Equal(PathFault.NotEmpty, full.Fault);
            Assert.True(File.Exists(tree.R("out/full/report.txt")));
            Assert.False(escaped, mode.ToString());
            Assert.Equal(PathFault.LinkRefused, decision.Fault);
            Assert.True(Directory.Exists(tree.R("out/escape")));
            Assert.True(Directory.Exists(tree.O("empty")));
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates the conditional deletion through the public API in every link mode: a generated file whose content
    ///     the predicate recognizes is deleted, a file the user edited is kept, and a file changed while it is inspected
    ///     is never deleted with its new content (refused as changed on Linux and macOS, where the change lands; on
    ///     Windows the change cannot land while the file is held, so the inspected content is what is deleted).
    /// </summary>
    [Fact]
    public void FileScope_DeleteIf_AcceptedDeclinedAndChanged_DeletesOnlyTheAcceptedFile()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: a predicate that accepts only the generated content
            using var tree = new TestTree();
            tree.Write("out/generated.txt", "GENERATED");
            tree.Write("out/edited.txt", "EDITED BY HAND");
            tree.Write("out/racing.txt", "GENERATED");
            using var scope = tree.OpenScope(mode);
            static bool IsGenerated(Stream stream)
            {
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd() == "GENERATED";
            }

            // Act
            var generated = scope.DeleteIf("out/generated.txt", IsGenerated);
            var edited = scope.DeleteIf("out/edited.txt", IsGenerated);
            var racing = scope.TryDeleteIf(
                "out/racing.txt",
                stream =>
                {
                    var accepted = IsGenerated(stream);
                    Record.Exception(() => File.AppendAllText(tree.R("out/racing.txt"), " AND EDITED"));
                    return accepted;
                },
                out var racingDeleted,
                out var racingDecision);

            // Assert
            Assert.True(generated, mode.ToString());
            Assert.False(edited, mode.ToString());
            Assert.False(File.Exists(tree.R("out/generated.txt")));
            Assert.Equal("EDITED BY HAND", File.ReadAllText(tree.R("out/edited.txt")));
            if (OperatingSystem.IsWindows())
            {
                Assert.True(racing && racingDeleted, mode.ToString());
                Assert.False(File.Exists(tree.R("out/racing.txt")));
            }
            else
            {
                Assert.False(racingDeleted, mode.ToString());
                Assert.Equal(PathFault.Changed, racingDecision.Fault);
                Assert.Equal("GENERATED AND EDITED", File.ReadAllText(tree.R("out/racing.txt")));
            }
        }
    }

    /// <summary>
    ///     Validates the crash cleanup through the public API in every link mode: a streaming atomic write in progress keeps
    ///     its content in a temporary file of the stable pattern beside the output, which a killed run leaves behind
    ///     (recreated here after the stream is disposed, as a killed run never disposes it); once it is old enough the
    ///     cleanup removes exactly that file, the output and other entries are kept, and a later write of the same output
    ///     succeeds.
    /// </summary>
    [Fact]
    public void FileScope_StaleTemporaries_CrashLeftoverBesideOutput_CleanedUpOutputKept()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: write an output, then abandon a second write of it after part of the content
            using var tree = new TestTree();
            tree.Write("out/notes.txt", "NOTES");
            using var scope = tree.OpenScope(mode);
            scope.WriteAllText("out/report.txt", "FIRST");
            string? leftover;
            using (var abandoned = scope.OpenWriteAtomic("out/report.txt"))
            {
                abandoned.Write("PART"u8);
                leftover = Directory.GetFiles(tree.R("out")).Select(Path.GetFileName).Single(name => Scope.IsTemporaryName(name!));
            }

            tree.Write("out/" + leftover, "PART");
            File.SetLastWriteTimeUtc(tree.R("out/" + leftover), DateTime.UtcNow.AddHours(-2));

            // Act
            var removed = scope.DeleteStaleTemporaries("out", TimeSpan.FromHours(1));
            scope.WriteAllText("out/report.txt", "SECOND");

            // Assert
            Assert.Equal(1, removed);
            Assert.Equal(
                ["notes.txt", "report.txt"],
                Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
            Assert.Equal("SECOND", File.ReadAllText(tree.R("out/report.txt")));
            Assert.Equal("NOTES", File.ReadAllText(tree.R("out/notes.txt")));
        }
    }

    /// <summary>
    ///     Validates the durability option through the public API: by default an atomic write flushes the content and the
    ///     destination folder (observed on the primitives), a relaxed scope flushes nothing, and in both a hard link at the
    ///     destination is replaced, never written through, and no temporary file remains.
    /// </summary>
    [Fact]
    public void FileScope_Durability_DefaultAndRelaxed_OutputReplacedAtomically()
    {
        foreach (var durability in Enum.GetValues<Durability>())
        {
            // Arrange: root/hl.txt is a second name of outside/secret.txt
            using var tree = new TestTree();
            tree.Folder("out");
            tree.HardLink("out/hl.txt", tree.O("secret.txt"));
            var before = tree.OutsideSnapshot();
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            var flushes = 0;
            primitives.Before = (operation, _) =>
                flushes += operation is PrimitiveOperation.FlushFile or PrimitiveOperation.FlushFolder ? 1 : 0;
            using var scope = tree.OpenScope(LinkMode.Follow, primitives, durability: durability);

            // Act
            scope.WriteAllText("out/hl.txt", "NEW");
            scope.Write("out/report.txt", stream => stream.Write("REPORT"u8));

            // Assert
            Assert.Equal(durability, scope.Durability);
            Assert.Equal(durability == Durability.Durable ? 4 : 0, flushes);
            Assert.Equal("NEW", File.ReadAllText(tree.R("out/hl.txt")));
            Assert.Equal("REPORT", File.ReadAllText(tree.R("out/report.txt")));
            Assert.Equal(before, tree.OutsideSnapshot());
            Assert.Equal(["hl.txt", "report.txt"], Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    ///     Validates through the public API that a block-mode scope names the refused link in the path the caller wrote:
    ///     the message names the written link component and the exception and decision carry it as LinkPath, while the
    ///     link's target, outside the roots, is named nowhere and nothing outside is read.
    /// </summary>
    [Fact]
    public void FileScope_LinkRefused_LinkInPath_MessageNamesLinkNotTarget()
    {
        // Arrange: root/docs/shared is a link to the outside folder
        using var tree = new TestTree();
        tree.Folder("docs");
        tree.FolderLink("docs/shared", tree.Outside);
        using var scope = Scope.Contained(tree.Root, [tree.Root]);

        // Act
        var error = Assert.Throws<PathAccessException>(() => scope.ReadAllText("docs/shared/secret.txt"));
        var tried = scope.TryReadAllText("docs/shared/secret.txt", out var text, out var decision);

        // Assert
        Assert.Equal(PathFault.LinkRefused, error.Fault);
        Assert.Equal("docs/shared", error.LinkPath);
        Assert.Equal(
            "Path 'docs/shared/secret.txt' passes through the symbolic link or junction 'docs/shared' that the scope refuses; name the link's target directly or use a link mode that allows links.",
            error.Message);
        Assert.False(tried);
        Assert.Null(text);
        Assert.Equal(error.LinkPath, decision.LinkPath);
        Assert.Equal(error.Message, decision.Message);
        Assert.DoesNotContain(tree.Outside, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Validates contained listing: a folder is listed with a link to the outside reported as a link and not
    ///     followed, and listing through that link is refused, so no outside name is revealed.
    /// </summary>
    [Fact]
    public void FileScope_ContainedList_LinkToOutside_ReportedNotFollowed()
    {
        foreach (var (mode, fault) in new[] { (LinkMode.Within, PathFault.OutsideRoots), (LinkMode.Block, PathFault.LinkRefused) })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a.txt");
            tree.FolderLink("escape", tree.Outside);
            using var scope = tree.OpenScope(mode);

            // Act
            var listing = scope.List(".");
            var refused = scope.TryList("escape", out _, out var decision);

            // Assert
            Assert.Equal(["a.txt", "escape"], listing.Select(entry => entry.Name));
            Assert.Equal(EntryKind.Link, listing[1].Kind);
            Assert.DoesNotContain(listing, entry => entry.Name == "secret.txt");
            Assert.False(refused);
            Assert.Equal(fault, decision.Fault);
        }
    }

    /// <summary>
    ///     Validates entry metadata: existence and the kind, length, link count, and last write time of a file are
    ///     reported from the opened entry, a missing entry does not exist, and a path through a link to the outside is
    ///     refused rather than reported as missing.
    /// </summary>
    [Fact]
    public void FileScope_GetInfo_FileMissingAndOutside_FactsOrRefusal()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt", "12345");
        tree.FolderLink("escape", tree.Outside);
        var written = File.GetLastWriteTimeUtc(tree.R("f.txt"));
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var info = scope.GetInfo("f.txt");
        var exists = scope.Exists("f.txt");
        var missing = scope.Exists("missing.txt");
        var outside = Assert.Throws<PathAccessException>(() => scope.Exists("escape/f.txt"));

        // Assert
        Assert.Equal(EntryKind.File, info.Kind);
        Assert.Equal(5, info.Length);
        Assert.Equal(1, info.LinkCount);
        Assert.True(Math.Abs((info.LastWriteTimeUtc - written).TotalSeconds) < 1, info.LastWriteTimeUtc.ToString("O", CultureInfo.InvariantCulture));
        Assert.True(exists);
        Assert.False(missing);
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
    }

    /// <summary>
    ///     Validates the non-throwing forms: a refused write, creation, deletion, and read each return false with the
    ///     decision's fault and a message naming the path, without throwing.
    /// </summary>
    [Fact]
    public void FileScope_TryForms_RefusedOperations_ReturnDecision()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.OpenScope(LinkMode.Within);
        const string Outside = "../outside/f.txt";

        // Act
        var wrote = scope.TryWriteAllText(Outside, "X", out var write);
        var created = scope.TryCreateNew(Outside, out _, out var create);
        var deleted = scope.TryDelete(Outside, out var delete);
        var madeFolder = scope.TryCreateFolder("../outside/new", out _, out var createFolder);
        var moved = scope.TryMove(Outside, "g.txt", false, out var move);
        var movedIn = scope.TryMove("g.txt", Outside, false, out var moveIn);
        var read = scope.TryReadAllBytes(Outside, out _, out var readDecision);

        // Assert
        Assert.False(wrote || created || deleted || madeFolder || moved || movedIn || read);
        Assert.All([write, create, delete, move, moveIn, readDecision], decision =>
        {
            Assert.Equal(PathFault.OutsideRoots, decision.Fault);
            Assert.Contains("'" + Outside + "'", decision.Message, StringComparison.Ordinal);
        });
        Assert.Equal(PathFault.OutsideRoots, createFolder.Fault);
        Assert.Contains("'../outside/new'", createFolder.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates the access rules: a read-only scope allows reads and refuses writes with Denied, and checks report
    ///     the same decisions without I/O.
    /// </summary>
    [Fact]
    public void FileScope_AccessRules_ReadOnlyScope_RefusesWritesWithDenied()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        using var scope = Scope.Create(new ScopeOptions
        {
            BaseDirectory = tree.Root,
            LinkMode = LinkMode.Within,
            Roots = ["."],
            ReadOnly = true,
        });

        // Act
        var read = scope.ReadAllText("f.txt");
        var error = Assert.Throws<PathAccessException>(() => scope.WriteAllText("f.txt", "X"));

        // Assert
        Assert.True(scope.IsReadOnly);
        Assert.Equal(TestTree.Inside, read);
        Assert.Equal(PathFault.Denied, error.Fault);
        Assert.True(scope.Check("f.txt", ScopeAccess.Read).IsAllowed);
        Assert.Equal(PathFault.Denied, scope.Check("f.txt", ScopeAccess.Write).Fault);
        Assert.Equal(TestTree.Inside, File.ReadAllText(tree.R("f.txt")));
    }
    /// <summary>
    ///     Validates that input faults are argument exceptions.
    /// </summary>
    [Fact]
    public void FileScope_Errors_InputFault_IsArgumentException()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        var error = Record.Exception(() => FsPath.ResolveUnder(tree.Root, "../x"));

        // Assert
        Assert.IsType<PathException>(error);
        Assert.IsType<ArgumentException>(error, exactMatch: false);
    }

    /// <summary>
    ///     Validates that access refusals are unauthorized-access exceptions.
    /// </summary>
    [Fact]
    public void FileScope_Errors_AccessRefusal_IsUnauthorizedAccessException()
    {
        // Arrange
        using var tree = new TestTree();
        using var within = tree.OpenScope(LinkMode.Within);

        // Act
        var error = Record.Exception(() => within.ReadAllText("../outside/f.txt"));

        // Assert
        Assert.IsType<PathAccessException>(error);
        Assert.IsType<UnauthorizedAccessException>(error, exactMatch: false);
    }

    /// <summary>
    ///     Validates that the message of every fault is one line that names the input.
    /// </summary>
    [Fact]
    public void FileScope_Messages_EveryFault_OneLineWithInput()
    {
        foreach (var fault in Enum.GetValues<PathFault>().Where(f => f != PathFault.None))
        {
            // Act
            var input = new PathException(fault, "dir/in\nput.txt");
            var access = new PathAccessException(fault, "dir/in\nput.txt");

            // Assert
            foreach (var message in new[] { input.Message, access.Message })
            {
                Assert.DoesNotContain('\n', message);
                Assert.DoesNotContain('\r', message);
                Assert.Contains("dir/in?put.txt", message, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    ///     Validates that the library never references the console or process exit.
    /// </summary>
    [Fact]
    public void FileScope_Library_NoConsoleOrExitReferences()
    {
        // Arrange
        using var stream = File.OpenRead(typeof(FsPath).Assembly.Location);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();

        // Act: every type reference and every member reference on System.Environment
        var types = reader.TypeReferences.Select(h => reader.GetTypeReference(h))
            .Select(t => reader.GetString(t.Namespace) + "." + reader.GetString(t.Name)).ToList();
        var environmentMembers = reader.MemberReferences.Select(h => reader.GetMemberReference(h))
            .Where(m => m.Parent.Kind == HandleKind.TypeReference &&
                        Name(reader, (TypeReferenceHandle)m.Parent) == "System.Environment")
            .Select(m => reader.GetString(m.Name)).ToList();

        // Assert
        Assert.DoesNotContain("System.Console", types);
        Assert.DoesNotContain("Exit", environmentMembers);
        Assert.DoesNotContain("FailFast", environmentMembers);
    }

    /// <summary>
    ///     Validates that the library references only assemblies of the shared framework.
    /// </summary>
    [Fact]
    public void FileScope_Library_ReferencesOnlyFrameworkAssemblies()
    {
        // Arrange
        var frameworkFolder = Path.GetDirectoryName(typeof(object).Assembly.Location)!;

        // Act
        var references = typeof(FsPath).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        // Assert
        Assert.NotEmpty(references);
        Assert.All(references, name => Assert.True(File.Exists(Path.Join(frameworkFolder, name + ".dll")), name));
    }

    /// <summary>
    ///     Gets the injection points of a contained read: the kernel fast path, opening each name, and reading the
    ///     opened handle's facts and real path.
    /// </summary>
    /// <param name="names">The names the walk opens, in order.</param>
    /// <returns>The hook points as (operation, argument) pairs; a null argument matches any.</returns>
    private static IEnumerable<(PrimitiveOperation Operation, string? Argument)> Hooks(params string[] names) =>
        new (PrimitiveOperation, string?)[] { (PrimitiveOperation.KernelResolve, null) }
            .Concat(names.Select(n => (PrimitiveOperation.OpenChild, (string?)n)))
            .Concat([(PrimitiveOperation.GetInfo, null), (PrimitiveOperation.GetRealPath, null)]);

    /// <summary>
    ///     Runs a contained read with a swap injected at one hook point and asserts that it was refused or read the
    ///     original, that the outside is unchanged, and that no handle leaked.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="mode">The link mode.</param>
    /// <param name="hook">The hook point.</param>
    /// <param name="path">The path to read.</param>
    /// <param name="swap">The swap.</param>
    private static void AssertSwapIsSafe(TestTree tree, LinkMode mode, (PrimitiveOperation Operation, string? Argument) hook, string path, Action swap)
    {
        var before = tree.OutsideSnapshot();
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.OpenScope(mode, primitives);

        // The hook is armed after the scope is created, so it fires inside the read only
        var fired = false;
        primitives.Before = (operation, argument) =>
        {
            if (!fired && operation == hook.Operation && (hook.Argument is null || hook.Argument == argument))
            {
                // A handle the walk holds may pin the entry (Windows); the swap then cannot happen
                fired = true;
                try
                {
                    swap();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Pinned: the read must then complete on the original entry
                }
            }
        };

        var outcome = scope.Outcome(path);
        var label = $"{mode} at {hook.Operation}({hook.Argument}): {outcome}";
        // A block-mode read of an entry renamed after it was opened is refused as changed (its real path no longer spells
        // the requested names), and so is an entry whose name was removed after it was opened; every outcome other than
        // the original content is a refusal
        Assert.True(
            outcome is "read:INSIDE" or "refused:OutsideRoots" or "refused:LinkRefused" or "refused:NotFound" or "refused:Changed",
            label);
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.Empty(primitives.Leaked(scope.RootSet.Roots[0].Handle));
    }

    /// <summary>
    ///     Asserts on a real mount below the local root folder '/' that an operation is refused with NetworkRefused
    ///     without the opt-in and, with it, is allowed and marked reduced in its decision and result while the scope
    ///     reports race safety.
    /// </summary>
    /// <param name="path">The path below '/' on the mounted file system.</param>
    /// <param name="operation">The operation: its decision and the reduced flag of its result.</param>
    private static void AssertRealMountMarked(string path, Func<Scope, (PathDecision Decision, bool ResultReduced)> operation)
    {
        // Arrange: '/' as the root, which must itself be local (not inside an overlay container)
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        using (var slash = platform.OpenRoot("/"))
        {
            Assert.SkipUnless(platform.GetLocality(slash) == FileSystemLocality.Local, "'/' is not on a local file system");
        }

        var options = new ScopeOptions { BaseDirectory = "/", LinkMode = LinkMode.Within, Roots = ["/"] };
        using var refusing = Scope.Create(options);
        using var accepting = Scope.Create(options with { AcceptReducedGuarantees = true });

        // Act
        var (refused, _) = operation(refusing);
        var (crossed, resultReduced) = operation(accepting);

        // Assert
        Assert.Equal(PathFault.NetworkRefused, refused.Fault);
        Assert.True(crossed.IsAllowed, path);
        Assert.True(crossed.ReducedGuarantees);
        Assert.True(resultReduced);
        Assert.True(accepting.HasRaceSafety);
    }

    /// <summary>
    ///     Asserts on the local root folder '/', listed by primitives that ignore the entry types, that a contained listing
    ///     is refused with NetworkRefused without the opt-in and allowed and marked reduced with it, while the scope
    ///     reports race safety.
    /// </summary>
    /// <param name="primitives">The platform primitives with the entry types ignored.</param>
    private static void AssertUnknownEntryTypesListingMarked(IFileSystemPrimitives primitives)
    {
        // Arrange: '/' as the root, which must itself be local (not inside an overlay container)
        using (var slash = primitives.OpenRoot("/"))
        {
            Assert.SkipUnless(primitives.GetLocality(slash) == FileSystemLocality.Local, "'/' is not on a local file system");
        }

        var options = new ScopeOptions { BaseDirectory = "/", LinkMode = LinkMode.Within, Roots = ["/"] };
        using var refusing = Scope.Create(options, primitives);
        using var accepting = Scope.Create(options with { AcceptReducedGuarantees = true }, primitives);

        // Act
        var refused = refusing.TryList("/", out var none, out var decision);
        var listing = accepting.List("/");

        // Assert
        Assert.False(refused);
        Assert.Null(none);
        Assert.Equal(PathFault.NetworkRefused, decision.Fault);
        Assert.True(listing.ReducedGuarantees);
        Assert.NotEmpty(listing);
        Assert.True(accepting.HasRaceSafety);
    }

    /// <summary>
    ///     Asserts on a real mount below the local root folder '/' that, with reduced guarantees accepted in a scope that
    ///     reports race safety, a form that cannot report a reduced guarantee is refused with NetworkRefused while the
    ///     matching Try form is allowed and marked reduced.
    /// </summary>
    /// <param name="plain">The throwing form whose result cannot carry the reduced flag.</param>
    /// <param name="tryForm">The matching Try form, returning its decision.</param>
    private static void AssertRealMountPlainRefused(Action<Scope> plain, Func<Scope, PathDecision> tryForm)
    {
        // Arrange: '/' as the root, which must itself be local (not inside an overlay container)
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        using (var slash = platform.OpenRoot("/"))
        {
            Assert.SkipUnless(platform.GetLocality(slash) == FileSystemLocality.Local, "'/' is not on a local file system");
        }

        using var scope = Scope.Create(new ScopeOptions
        {
            BaseDirectory = "/",
            LinkMode = LinkMode.Within,
            Roots = ["/"],
            AcceptReducedGuarantees = true,
        });

        // Act
        var error = Record.Exception(() => plain(scope));
        var decision = tryForm(scope);

        // Assert
        Assert.True(scope.HasRaceSafety);
        Assert.Equal(PathFault.NetworkRefused, Assert.IsType<PathAccessException>(error).Fault);
        Assert.True(decision.IsAllowed);
        Assert.True(decision.ReducedGuarantees);
    }

    /// <summary>
    ///     Disposes an opened file and returns its reduced flag.
    /// </summary>
    /// <param name="file">The opened file.</param>
    /// <returns>The file's <see cref="ScopedFile.ReducedGuarantees"/>.</returns>
    private static bool ReducedAndDispose(ScopedFile file)
    {
        using (file)
        {
            return file.ReducedGuarantees;
        }
    }

    /// <summary>
    ///     Runs one raced operation, reporting an operating-system error (for example a sharing violation with the
    ///     attacker) as an outcome rather than a failure.
    /// </summary>
    /// <param name="operation">The operation, returning its outcome.</param>
    /// <returns>The outcome, or "error:{type}".</returns>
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
    /// <summary>
    ///     Moves a folder, reporting whether the operating system allowed it.
    /// </summary>
    /// <param name="from">The folder.</param>
    /// <param name="to">The new path.</param>
    /// <returns>True when moved.</returns>
    private static bool TryMove(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Gets the full name of a referenced type.
    /// </summary>
    /// <param name="reader">The metadata reader.</param>
    /// <param name="handle">The type reference.</param>
    /// <returns>The namespace-qualified name.</returns>
    private static string Name(MetadataReader reader, TypeReferenceHandle handle)
    {
        var type = reader.GetTypeReference(handle);
        return reader.GetString(type.Namespace) + "." + reader.GetString(type.Name);
    }
}
